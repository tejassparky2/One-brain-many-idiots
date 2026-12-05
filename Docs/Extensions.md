# Native extensions (Godot edition)

The Godot edition uses three open-source GDExtensions plus Godot's built-in Jolt physics and
Recast navigation. Each extension was **compiled from source in this repository's build
environment** (GitHub release downloads were not reachable), and the binaries are committed under
`godot/addons/`. The C# code never references them at compile time. It looks each class up at run
time (`scripts/World/Ext.cs`) and falls back to plain Godot when a class is missing, so the game
still runs on a platform with no binary.

| What | Library (licence) | Version / commit | Binaries | Used for | Fallback |
|---|---|---|---|---|---|
| Physics | Jolt, built into Godot 4.7 (MIT) | engine | — | Ragdoll, props, garden soil collision | — |
| Navigation | Recast/Detour, built into Godot's `NavigationServer3D` (zlib) | engine | — | Patio and kitchen navmeshes baked at load. Customers walk to tables and back. Bot-driven legs walk to the current job. | Straight-line paths until the map has synced |
| Landscape | [Terrain3D](https://github.com/TokisanGames/Terrain3D) (MIT) | `v1.1.0-stable` (629bbd6) | `addons/terrain_3d/bin/` linux `.so`, windows `.dll` | 192 m procedural height field around the restaurant, slope-based grass/rock texturing, terrain collision | A 72 m mesh plus `HeightMapShape3D` built from the same height function |
| Diggable soil | [Godot Voxel Tools](https://github.com/Zylann/godot_voxel) (MIT) | master 44ef4bf, godot-cpp 507ed9d | `addons/zylann.voxel/bin/` linux `.so`, windows `.dll` | Garden bed stored as an SDF in a `VoxelBuffer`, meshed with `VoxelMesherTransvoxel`. Digging carves the SDF; vegetables are buried in it. | A height-grid mesh carved the same way |
| VFX | [Effekseer for Godot 4](https://github.com/effekseer/EffekseerForGodot4) (MIT) | `1.80.7` (8706d29) | `addons/effekseer/bin/linux`, `bin/windows` | Hit sparks on falls, smash on breakage and trolley hits, holy glow on task steps and delivery, burner fire, a wind trail on throws, dust gusts when digging, frost on the slick-floor warning (`scripts/FX/Vfx.cs`) | The older Godot particle bursts in `Fx.cs` still play either way |

The Windows DLLs were cross-compiled with MinGW-w64. They import only `KERNEL32.dll` and
`msvcrt.dll` (no MinGW runtime DLLs needed). **None of them has been loaded on Windows yet.**

## Rebuilding

Each one is a standard `scons` build:

```bash
# Terrain3D 1.1.0 (bundles its own godot-cpp)
git clone --depth 1 -b v1.1.0-stable https://github.com/TokisanGames/Terrain3D && cd Terrain3D
git submodule update --init
scons platform=linux target=template_release
scons platform=windows use_mingw=yes target=template_release
# -> project/addons/terrain_3d/bin/libterrain.{linux.release.x86_64.so,windows.release.x86_64.dll}

# Voxel Tools as a GDExtension (needs a godot-cpp checkout)
export GODOT_CPP_PATH=/path/to/godot-cpp
scons platform=linux arch=x86_64 target=template_release use_static_cpp=yes voxel_tests=no
scons platform=windows arch=x86_64 use_mingw=yes target=template_release use_static_cpp=yes voxel_tests=no

# Effekseer for Godot 4 (generate godot-cpp bindings first, in Dev/Cpp)
scons platform=linux arch=x86_64 target=template_release
scons platform=windows arch=x86_64 use_mingw=yes target=template_release
```

Only release libraries are shipped. The `.gdextension` files map the debug (editor) slots to the
same release libraries.

## Switches

| Environment variable | Effect |
|---|---|
| `ONEBRAIN_NO_TERRAIN3D=1` | Use the mesh landscape |
| `ONEBRAIN_NO_VOXEL=1` | Use the height-grid soil |
| `ONEBRAIN_NO_EFFEKSEER=1` | No Effekseer effects |
| `ONEBRAIN_FORCE_TERRAIN3D=1` | Use Terrain3D even on a software Vulkan driver (see below) |

`--headless` runs (the tests) skip Terrain3D and Effekseer, because both need a real renderer. Voxel
Tools runs headless, so the kitchen test digs real voxel soil.

## What is verified

- All three extensions load in Godot 4.7 .NET on Linux, and their classes instantiate.
- **Voxel Tools**: the kitchen test digs all three vegetables out of the voxel soil with the
  ragdoll's hand, checks that a real hole exists (`SoilHeight < -0.08`) and grabs the tomato out of
  the bed. Passes.
- **Navigation**: the kitchen test asks for paths from the kitchen through the garden door, and
  from the patio entrance to a seat. Both are found. The match test runs with bot-driven legs.
- **Terrain3D 1.1.0**: renders and collides in the game under the **Compatibility (OpenGL)**
  renderer on Mesa llvmpipe. The chef stands on it and the slope shader paints rock on the hills.
- **Effekseer**: effects load without errors (apart from the lightning effects, which reference textures
  the sample pack does not include and are not used). Their on-screen scale has only been checked in
  software-rendered screenshots.

## Effekseer and quitting

Effekseer frees its manager in the extension's shutdown callback. If a `.efkefc` resource is still
alive after that, which happens when the last reference sits in a C# wrapper the .NET finalizer
releases during exit, releasing it touches engine objects that are already gone. The process then
aborts after the game has quit. It was intermittent, because it depended on GC timing. It was traced with a
symbol build of the extension (`EffekseerEffect::free` → `Effekseer::Setting::~Setting` →
`godot::memdelete<RefCounted>`). Every quit path (menu, window close, tests, screenshots) now goes
through `Vfx.QuitGracefully`, which:
1. frees every emitter and stops all effects;
2. drops the effect cache;
3. forces a GC with pending finalizers;
4. waits two frames, then quits.

Before the fix, 10 of 10 rendered runs with Effekseer on aborted on exit (outside a debugger). After it, 4 of 4 exited with code 0.

## What is not verified

- **Terrain3D under Forward+ (Vulkan)** crashes on this environment's software Vulkan driver
  (lavapipe): a segfault inside llvmpipe's JIT-compiled shader code. It happens in a five-line
  GDScript test project too, with 1.1.0 and 1.2-dev alike, and not under OpenGL on the same machine.
  So it looks like a lavapipe problem rather than a Terrain3D or game bug. The game therefore
  detects "Vulkan + llvmpipe" and uses the mesh landscape there. **On a real GPU Terrain3D is
  enabled but has not been seen running.** If it misbehaves, launch with `ONEBRAIN_NO_TERRAIN3D=1`.
- No extension has run on Windows.
- Performance on real hardware is unmeasured.
