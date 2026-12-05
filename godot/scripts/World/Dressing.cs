using System.Collections.Generic;
using Godot;

namespace OneBrain.Godot.World
{
    /// <summary>
    /// Set dressing from Poly Haven's CC0 model library (assets/cc0): garden tools by the soil bed,
    /// patio furniture where customers sit, street lamps and a menu board. Pure decoration - none of
    /// it collides, so it can never trap the body or the props.
    /// </summary>
    public static class Dressing
    {
        /// <summary>Patio tables (customers walk around them; each has two seats).</summary>
        public static readonly Vector3[] Tables = { new(0.6f, 0, 11.4f), new(4.2f, 0, 12.9f), new(13.8f, 0, 11.8f), new(10.4f, 0, 13.4f) };
        public static readonly Vector3 Entrance = new(19.5f, 0, 11.2f);

        public static IEnumerable<Vector3> Seats()
        {
            foreach (var t in Tables) { yield return t + new Vector3(-0.75f, 0, 0); yield return t + new Vector3(0.75f, 0, 0); }
        }

        public static void Build(Kitchen k)
        {
            var root = new Node3D { Name = "Dressing" };
            k.AddChild(root);
            float g = Landscape.Plateau;

            // garden corner
            Look.Model(root, "watering_can_metal_01", new Vector3(-4.85f, g, 4.45f), 0.6f);
            Look.Model(root, "rusted_spade_01", new Vector3(-0.75f, 0.05f, 4.25f), 1.2f);
            Look.Model(root, "wicker_basket_01", new Vector3(-2.3f, g, 4.55f), 0.2f);
            Look.Model(root, "wooden_crate_01", new Vector3(-5.1f, g, 2.6f), 0.4f);
            Look.Model(root, "wooden_crate_01", new Vector3(-5.05f, g + 0.42f, 2.65f), 1.1f, 0.85f);
            for (int i = 0; i < 3; i++) Look.Model(root, "planter_box_01", new Vector3(-4.2f + i * 1.4f, g, -0.55f), 0f, 0.9f);

            // patio: tables, chairs, lamps, menu board
            foreach (var t in Tables)
            {
                Look.Model(root, "round_wooden_table_01", t + new Vector3(0, 0.005f, 0), 0.3f);
                Look.Model(root, "WoodenChair_01", t + new Vector3(-0.75f, 0.005f, 0), Mathf.Pi / 2);
                Look.Model(root, "WoodenChair_01", t + new Vector3(0.75f, 0.005f, 0), -Mathf.Pi / 2);
            }
            foreach (var p in new[] { new Vector3(-3.6f, 0, 9.0f), new Vector3(16.6f, 0, 9.0f), new Vector3(7.2f, 0, 15.2f) })
            {
                if (Look.Model(root, "street_lamp_01", p, 0f) == null) continue;
                var lamp = new OmniLight3D { LightColor = new Color("ffcf8a"), LightEnergy = 1.2f, OmniRange = 6f, Position = p + new Vector3(0, 3.1f, 0), ShadowEnabled = false };
                root.AddChild(lamp);
            }
            Look.Model(root, "standing_chalkboard_01", new Vector3(17.6f, 0, 10.0f), -Mathf.Pi / 2.4f);
            Look.Label(root, "TODAY: SOUP\n(probably)", new Vector3(17.6f, 1.9f, 10.0f), 0.2f, "#fffdf4");
            Look.Model(root, "Lantern_01", new Vector3(11.4f, Kitchen.H, 7.7f), 0.4f, 0.9f);

            // kitchen dressing (high shelf and spare counter space only, clear of every station)
            Look.Model(root, "metal_jug", new Vector3(7.75f, 2.03f, 0.15f), 0.3f, 0.8f);
            Look.Model(root, "pot_enamel_01", new Vector3(4.35f, 2.03f, 0.15f), 0f, 0.8f);
            Look.Model(root, "wooden_cutting_board", new Vector3(2.45f, Kitchen.H + 0.01f, 0.25f), 0.2f, 0.9f);
            Look.Model(root, "wooden_spoon", new Vector3(11.55f, Kitchen.H + 0.02f, 0.55f), 1.2f);
        }
    }
}
