using System.Collections.Generic;
using System.Linq;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Game.Rooms
{
    /// <summary>
    /// Tracks who *really* drove each memorable moment (true controller, including hijacks) so the
    /// results screen can reveal it. Highlight scores are a heuristic for "probably notable", not a
    /// claim about what is funny; players can bookmark moments themselves.
    /// </summary>
    public sealed class MatchStats
    {
        public sealed class Highlight
        {
            public float At;
            public string Kind;
            public string Text;
            public int Controller = -1;
            public int Channel = -1;
            public bool Hijacked;
            public int Score;
        }

        public readonly Dictionary<PlayerId, Dictionary<string, int>> Counters = new Dictionary<PlayerId, Dictionary<string, int>>();
        public readonly List<Highlight> Highlights = new List<Highlight>();
        public readonly List<Highlight> Bookmarks = new List<Highlight>();
        public readonly Dictionary<PlayerId, string> Predictions = new Dictionary<PlayerId, string>();

        private void Count(PlayerId p, string key)
        {
            if (!p.IsValid) return;
            if (!Counters.TryGetValue(p, out var d)) Counters[p] = d = new Dictionary<string, int>();
            d.TryGetValue(key, out int n);
            d[key] = n + 1;
        }

        public int Get(PlayerId p, string key) => Counters.TryGetValue(p, out var d) && d.TryGetValue(key, out int n) ? n : 0;

        public void Record(WorldEvent e, BodyInputRouter router, float activeSeconds, float missionSeconds)
        {
            var ctrl = PlayerId.None;
            bool hijacked = false;
            if (e.Channel.HasValue)
            {
                var eff = router.GetEffective(e.Channel.Value);
                ctrl = eff.Controller;
                hijacked = eff.Source == ControlSource.Hijacker;
            }

            int score = 0;
            string text = null;
            string ch = e.Channel.HasValue ? BodyChannels.DisplayName(e.Channel.Value) : "the body";
            switch (e.Kind)
            {
                case WorldEventKind.Drop: Count(ctrl, "drops"); score = e.Text == "soup_bowl" || e.Text == "soup_pot" ? 6 : 2; text = ch + " dropped the " + Pretty(e.Text); break;
                case WorldEventKind.Break: Count(ctrl, "breaks"); score = 7; text = "The " + Pretty(e.Text) + " shattered"; break;
                case WorldEventKind.Spill: Count(ctrl, "spills"); score = 8; text = ch + " spilled the " + Pretty(e.Text); break;
                case WorldEventKind.Fall: Count(ctrl, "falls"); score = 6; text = "Faceplant! (" + ch + " lost it)"; break;
                case WorldEventKind.Throw: Count(ctrl, "throws"); score = 3; text = ch + " threw the " + Pretty(e.Text); break;
                case WorldEventKind.Kick: Count(ctrl, "kicks"); score = e.Text == "hit" ? 2 : 0; text = ch + " kicked something"; break;
                case WorldEventKind.Chop: Count(ctrl, "chops"); break;
                case WorldEventKind.Stir: Count(ctrl, "stirs"); break;
                case WorldEventKind.Grab: Count(ctrl, "grabs"); break;
                case WorldEventKind.Tug: score = 5; text = "Tug of war over the " + Pretty(e.Text); break;
                case WorldEventKind.CartHit: score = 6; text = "Run over by the delivery cart"; break;
                case WorldEventKind.WrongDelivery: Count(ctrl, "wrong"); score = 9; text = "Soup served to the wrong customer"; break;
                case WorldEventKind.Delivered:
                    Count(ctrl, "delivered");
                    score = missionSeconds - activeSeconds < 30 ? 10 : 5;
                    text = missionSeconds - activeSeconds < 30 ? "Last-second delivery!" : "Soup delivered";
                    break;
            }
            if (score > 0 && text != null)
                Highlights.Add(new Highlight { At = activeSeconds, Kind = e.Kind.ToString(), Text = text, Controller = ctrl.Value, Channel = e.Channel.HasValue ? (int)e.Channel.Value : -1, Hijacked = hijacked, Score = score + (hijacked ? 4 : 0) });
        }

        private static string Pretty(string tag) => (tag ?? "thing").Replace('_', ' ');

        public List<Dictionary<string, object>> TopHighlights(int n)
        {
            return Highlights.OrderByDescending(h => h.Score).ThenBy(h => h.At).Take(n).OrderBy(h => h.At).Select(ToDict).ToList();
        }

        public static Dictionary<string, object> ToDict(Highlight h) => new Dictionary<string, object>
        {
            ["at"] = TimeFormat.Clock((int)(h.At * 50), 50), ["kind"] = h.Kind, ["text"] = h.Text,
            ["p"] = h.Controller, ["c"] = h.Channel, ["hijacked"] = h.Hijacked,
        };

        /// <summary>Joke awards for presentation only. None rewards losing the mission on purpose.</summary>
        public List<Dictionary<string, object>> Awards(MatchController match)
        {
            var awards = new List<Dictionary<string, object>>();
            var players = match.Players.All;
            void Best(string key, string title, string blurb, bool crewOnly = false)
            {
                PlayerSession best = null;
                int bestN = 0;
                foreach (var p in players)
                {
                    if (crewOnly && p.ServerRole == Role.Saboteur) continue;
                    int n = Get(p.Id, key);
                    if (n > bestN) { bestN = n; best = p; }
                }
                if (best != null)
                {
                    string t = title.Replace("{channel}", best.AssignedChannels.Count > 0 ? BodyChannels.DisplayName(best.AssignedChannels[0]) : "Limb");
                    awards.Add(new Dictionary<string, object> { ["title"] = t, ["p"] = best.Id.Value, ["blurb"] = blurb.Replace("{n}", bestN.ToString()) });
                }
            }
            Best("drops", "Professional Butterfingers", "dropped things {n} times");
            Best("falls", "World's Worst {channel}", "caused {n} falls");
            Best("spills", "Certified Soup Destroyer", "{n} spills");
            Best("chops", "Employee of the Minute", "{n} chops", crewOnly: true);
            Best("delivered", "Accidental Hero", "got the soup to the customer", crewOnly: true);
            Best("throws", "Kitchen Quarterback", "threw {n} things");

            // Most suspicious innocent: crew member who received the most votes.
            var votesAgainst = new Dictionary<PlayerId, int>();
            foreach (var v in match.Result?.Votes ?? new List<VoteOutcome>())
                foreach (var kv in v.Tallies) { votesAgainst.TryGetValue(kv.Key, out int n); votesAgainst[kv.Key] = n + kv.Value; }
            var sus = players.Where(p => p.ServerRole == Role.Crew && votesAgainst.TryGetValue(p.Id, out int n) && n > 0).OrderByDescending(p => votesAgainst[p.Id]).FirstOrDefault();
            if (sus != null) awards.Add(new Dictionary<string, object> { ["title"] = "Most Suspicious Innocent", ["p"] = sus.Id.Value, ["blurb"] = votesAgainst[sus.Id] + " votes against an innocent" });

            var sab = match.Players.Saboteur;
            if (sab != null && match.Result != null && !match.Result.SaboteurIdentified && match.Result.Hijacks.Count >= 2)
                awards.Add(new Dictionary<string, object> { ["title"] = "Master Manipulator", ["p"] = sab.Id.Value, ["blurb"] = match.Result.Hijacks.Count + " hijacks, never caught" });
            return awards;
        }
    }
}
