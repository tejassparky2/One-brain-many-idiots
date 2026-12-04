using System.Collections.Generic;

namespace OneBrain.Game.Sim
{
    public enum ObjKind
    {
        Carrot = 0,
        Tomato,
        Onion,
        PrepBowl,
        Knife,
        Ladle,
        Pot,
        SoupBowl,
        Sponge,
    }

    public sealed class Counter
    {
        public string Name;
        public Rect Area;
        public Counter(string name, Rect area) { Name = name; Area = area; }
    }

    /// <summary>
    /// Kitchen Catastrophe greybox. 12 x 8 m room; counters along the north wall hold the cooking
    /// line, an island blocks the middle, the sink is south-west and the service hatch south-east.
    /// </summary>
    public static class KitchenLayout
    {
        public const float Width = 12f;
        public const float Depth = 8f;
        public const float CounterHeight = 0.9f;

        public static readonly Rect Room = new Rect(0, 0, Width, Depth);

        public static readonly List<Counter> Counters = new List<Counter>
        {
            new Counter("north", new Rect(0.4f, 0f, 11.6f, 0.75f)),
            new Counter("island", new Rect(4.6f, 3.5f, 7.2f, 4.6f)),
            new Counter("sink", new Rect(0.4f, 7.25f, 3.2f, 8f)),
            new Counter("hatch", new Rect(7.2f, 7.25f, 11.6f, 8f)),
        };

        // Stations (all on counter tops)
        public static readonly Vec2 PantryCrate = new Vec2(1.3f, 0.35f);
        public static readonly Vec2 PrepBowlHome = new Vec2(3.4f, 0.4f);
        public static readonly Vec2 KnifeHome = new Vec2(5.0f, 0.4f);
        public static readonly Vec2 ChoppingBoard = new Vec2(6.4f, 0.4f);
        public static readonly Vec2 Stove = new Vec2(8.4f, 0.4f);
        public static readonly Vec2 StoveDial = new Vec2(8.4f, 0.68f);
        public static readonly Vec2 LadleHome = new Vec2(9.2f, 0.4f);
        public static readonly Vec2 RecipeCard = new Vec2(9.9f, 0.05f);
        public static readonly Vec2 BowlShelf = new Vec2(10.9f, 0.4f);
        public static readonly Vec2 SinkBasin = new Vec2(2.3f, 7.62f);
        public static readonly Vec2 SpongeHome = new Vec2(1.2f, 7.62f);
        public static readonly Vec2 GreaseSpot = new Vec2(5.9f, 4.05f);
        public static readonly Vec2 CustomerA = new Vec2(8.4f, 7.62f);
        public static readonly Vec2 CustomerB = new Vec2(10.6f, 7.62f);
        public static readonly Rect HatchArea = new Rect(7.2f, 7.25f, 11.6f, 8f);

        public static readonly Vec2 Spawn = new Vec2(2.6f, 4.0f);

        public static Vec2 HomeOf(ObjKind k)
        {
            switch (k)
            {
                case ObjKind.Carrot: return new Vec2(0.9f, 0.4f);
                case ObjKind.Tomato: return new Vec2(1.35f, 0.4f);
                case ObjKind.Onion: return new Vec2(1.8f, 0.4f);
                case ObjKind.PrepBowl: return PrepBowlHome;
                case ObjKind.Knife: return KnifeHome;
                case ObjKind.Ladle: return LadleHome;
                case ObjKind.Pot: return Stove;
                case ObjKind.SoupBowl: return BowlShelf;
                default: return SpongeHome;
            }
        }

        public static string Tag(ObjKind k)
        {
            switch (k)
            {
                case ObjKind.Carrot: return "carrot";
                case ObjKind.Tomato: return "tomato";
                case ObjKind.Onion: return "onion";
                case ObjKind.PrepBowl: return "prep_bowl";
                case ObjKind.Knife: return "knife";
                case ObjKind.Ladle: return "ladle";
                case ObjKind.Pot: return "soup_pot";
                case ObjKind.SoupBowl: return "soup_bowl";
                default: return "sponge";
            }
        }

        public static bool IsIngredient(ObjKind k) => k == ObjKind.Carrot || k == ObjKind.Tomato || k == ObjKind.Onion;

        public static Counter CounterAt(Vec2 p, float margin = 0.02f)
        {
            foreach (var c in Counters) if (c.Area.Contains(p, margin)) return c;
            return null;
        }
    }
}
