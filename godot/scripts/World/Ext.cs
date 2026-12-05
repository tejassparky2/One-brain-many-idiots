using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// Optional native GDExtensions (built from source into godot/addons, see Docs/Extensions.md):
    /// Terrain3D (landscape), Voxel Tools (diggable soil) and Effekseer (VFX). Everything that uses
    /// one checks here first and falls back to plain Godot when a platform has no binary, so the
    /// game never depends on them to run.
    /// </summary>
    public static class Ext
    {
        public static bool Has(string cls) => ClassDB.ClassExists(cls) && ClassDB.CanInstantiate(cls);

        /// <summary>The dummy renderer used by --headless can't host Terrain3D's clipmap.</summary>
        public static bool Rendering => DisplayServer.GetName() != "headless";

        /// <summary>Switch one off for troubleshooting: ONEBRAIN_NO_TERRAIN3D / _NO_VOXEL / _NO_EFFEKSEER = 1.</summary>
        private static bool Off(string name) => OS.GetEnvironment("ONEBRAIN_NO_" + name) == "1";

        /// <summary>
        /// Mesa's CPU Vulkan driver (lavapipe/llvmpipe) segfaults in its JIT while running Terrain3D's
        /// shaders under Forward+ (seen with Terrain3D 1.1.0 and 1.2-dev on Godot 4.7). The same
        /// terrain renders fine under the Compatibility (OpenGL) renderer on the same machine, so only
        /// that one combination falls back to the mesh ground. ONEBRAIN_FORCE_TERRAIN3D=1 overrides.
        /// </summary>
        public static bool SoftwareVulkan =>
            RenderingServer.GetCurrentRenderingDriverName() == "vulkan" &&
            RenderingServer.GetVideoAdapterName().ToLowerInvariant().Contains("llvmpipe");

        public static bool Terrain => Has("Terrain3D") && Rendering && !Off("TERRAIN3D")
            && (!SoftwareVulkan || OS.GetEnvironment("ONEBRAIN_FORCE_TERRAIN3D") == "1");
        public static bool Voxel => Has("VoxelBuffer") && Has("VoxelMesherTransvoxel") && !Off("VOXEL");
        public static bool Effekseer => Has("EffekseerEmitter3D") && Rendering && !Off("EFFEKSEER");

        public static GodotObject New(string cls) => ClassDB.Instantiate(cls).AsGodotObject();

        public static string Summary() =>
            $"Terrain3D {(Has("Terrain3D") ? "yes" : "no")}, Voxel {(Voxel ? "yes" : "no")}, Effekseer {(Has("EffekseerEmitter3D") ? "yes" : "no")}";
    }
}
