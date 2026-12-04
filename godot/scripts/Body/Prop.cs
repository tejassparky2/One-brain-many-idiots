using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.Body
{
    public enum PropKind { Carrot, Tomato, Onion, PrepBowl, Knife, Ladle, Pot, SoupBowl, Sponge }

    /// <summary>A physics object the hands can grab. Kitchen logic reads its state.</summary>
    public partial class Prop : RigidBody3D
    {
        public static readonly List<Prop> All = new List<Prop>();

        public PropKind Kind;
        public ActiveRagdoll HeldBy { get; private set; }
        public readonly bool[] HeldByHand = new bool[2];
        public bool Held => HeldBy != null;
        public int HandCount => (HeldByHand[0] ? 1 : 0) + (HeldByHand[1] ? 1 : 0);
        /// <summary>Contents for containers: vegetables in a bowl or pot.</summary>
        public int Contents;
        public bool Chopped;
        public bool Full;       // soup bowl filled / pot cooked
        public bool Broken;
        public float GrabRadius = 0.12f;
        public string Tag => Kind switch
        {
            PropKind.PrepBowl => "prep_bowl", PropKind.SoupBowl => "soup_bowl", PropKind.Pot => "soup_pot",
            _ => Kind.ToString().ToLowerInvariant(),
        };
        public bool IsVegetable => Kind == PropKind.Carrot || Kind == PropKind.Tomato || Kind == PropKind.Onion;
        public Vector3 Home;
        public float RestHeight = 0.05f;
        /// <summary>Visual children toggled by kitchen rules (vegetable pieces, soup surface).</summary>
        public Node3D[] Pieces = new Node3D[0];
        public Node3D Soup;
        public string SoupColor = "e0602a";

        /// <summary>Updates the contents visuals from Contents / Chopped / Full.</summary>
        public void Refresh()
        {
            for (int i = 0; i < Pieces.Length; i++)
            {
                int veg = i % 3;
                bool show = Kind == PropKind.Pot ? (!Full && Contents > 0 && i < 6) : Chopped ? veg < Contents : i < Contents;
                Pieces[i].Visible = show;
                Pieces[i].Scale = Vector3.One * (Chopped || Kind == PropKind.Pot ? 0.55f : 1f);
            }
            if (Soup != null) Soup.Visible = Full;
        }

        /// <summary>Containers stay level while carried (they hang on a ball joint and self-right).</summary>
        public bool KeepUpright => Kind == PropKind.Pot || Kind == PropKind.SoupBowl || Kind == PropKind.PrepBowl;

        public override void _PhysicsProcess(double delta)
        {
            if (!Held || !KeepUpright) return;
            var up = GlobalBasis.Y;
            var axis = up.Cross(Vector3.Up);
            var st = PhysicsServer3D.BodyGetDirectState(GetRid());
            if (st == null) return;
            var inv = st.InverseInertia;
            float invAvg = (inv.X + inv.Y + inv.Z) / 3f;
            if (invAvg <= 0f) return;
            float inertia = 1f / invAvg;
            const float w0 = 14f, zeta = 0.8f;
            var w = AngularVelocity;
            ApplyTorque((axis * w0 * w0 - w * 2f * zeta * w0) * inertia);
        }

        public override void _EnterTree() { All.Add(this); }
        public override void _ExitTree() { All.Remove(this); }

        public void OnGrabbed(ActiveRagdoll by, int hand)
        {
            HeldBy = by;
            HeldByHand[hand] = true;
            GravityScale = 0.15f; // carried objects are easy to lift; arms still feel their mass
        }

        public void OnReleased(ActiveRagdoll by, int hand)
        {
            HeldByHand[hand] = false;
            if (!HeldByHand[0] && !HeldByHand[1]) { HeldBy = null; GravityScale = 1f; }
        }

        public static Prop Nearest(Vector3 p, float radius, ActiveRagdoll exceptHeldBy = null)
        {
            Prop best = null;
            float bd = float.MaxValue;
            foreach (var o in All)
            {
                if (!o.Visible || o.Broken) continue;
                float d = o.GlobalPosition.DistanceTo(p) - o.GrabRadius;
                if (d < radius && d < bd) { bd = d; best = o; }
            }
            return best;
        }
    }
}
