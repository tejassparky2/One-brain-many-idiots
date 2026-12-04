using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using OneBrain.Core;

namespace OneBrain.Game.Rooms
{
    /// <summary>
    /// Wire format (JSON). Every GameEvent is converted here and only here, which makes this the
    /// single place to audit for hidden-information leaks. ServerOnly events have no conversion.
    /// </summary>
    public static class Protocol
    {
        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = false };

        public static string Serialize(object o) => JsonSerializer.Serialize(o, Json);

        public static double R(float v) => Math.Round(v, 3);

        public static Dictionary<string, object> Msg(string type) => new Dictionary<string, object> { ["t"] = type };

        /// <summary>Converts an event for a client. Returns null for events that must never leave the server.</summary>
        public static Dictionary<string, object> Event(GameEvent e, int tickRate)
        {
            var d = Msg("ev");
            d["at"] = Math.Round(e.ActiveTick / (double)tickRate, 2);
            switch (e)
            {
                case PhaseChangedEvent p:
                    d["k"] = "phase"; d["phase"] = p.Phase.ToString(); break;
                case ChannelAssignmentsPublishedEvent a:
                    d["k"] = "assign"; d["owners"] = BodyChannels.All.Select(c => a.Owners.TryGetValue(c, out var o) ? o.Value : -1).ToArray(); break;
                case RoleBriefingEvent b:
                    d["k"] = "brief"; d["role"] = b.Role.ToString(); d["channels"] = b.Channels.Select(c => (int)c).ToArray(); d["objectives"] = b.Objectives.ToArray(); break;
                case MatchEndedEvent m:
                    d["k"] = "end"; d["result"] = Result(m.Result); break;
                case PlayerConnectionEvent c:
                    d["k"] = "conn"; d["p"] = c.Player.Value; d["change"] = c.Change.ToString(); break;
                case ChannelPilotChangedEvent pc:
                    d["k"] = "pilot"; d["c"] = (int)pc.Channel; d["p"] = pc.Pilot.Value; break;
                case HijackStatusEvent h:
                    d["k"] = "hijack"; d["active"] = h.Active; d["c"] = (int)h.Target; d["charges"] = h.RemainingCharges;
                    d["until"] = Math.Round(h.ActiveUntilTick / (double)tickRate, 2); d["note"] = h.Note; break;
                case ControlOverriddenEvent co:
                    d["k"] = "override"; d["c"] = (int)co.Channel; d["on"] = co.Overridden; break;
                case TaskStateChangedEvent ts:
                    d["k"] = "task"; d["id"] = ts.TaskId; d["s"] = ts.State.ToString(); d["n"] = ts.StepsCompleted; d["of"] = ts.StepCount; break;
                case SecretMissionUpdateEvent sm:
                    d["k"] = "mission"; d["id"] = sm.MissionId; d["s"] = sm.State.ToString(); d["note"] = sm.RewardNote; break;
                case PrivateObservationEvent po:
                    d["k"] = "obs"; d["inc"] = po.IncidentId; d["c"] = (int)po.Channel; d["you"] = po.YouWereInControl; break;
                case MeetingBoardEvent mb:
                    d["k"] = "board"; d["i"] = mb.MeetingIndex; d["need"] = mb.VotesRequired;
                    d["voters"] = mb.EligibleVoters.Select(p => p.Value).ToArray();
                    d["cands"] = mb.Candidates.Select(p => p.Value).ToArray();
                    d["incidents"] = mb.Incidents.Select(i => new Dictionary<string, object> { ["id"] = i.Id, ["text"] = i.Describe(tickRate) }).ToArray();
                    d["traces"] = mb.Traces.Select(t => new Dictionary<string, object> { ["at"] = TimeFormat.Clock(t.ApproxActiveTick, tickRate), ["cands"] = t.Candidates.Select(p => p.Value).ToArray() }).ToArray();
                    break;
                case VoteAcknowledgedEvent va:
                    d["k"] = "voted"; d["target"] = va.Choice.Target.Value; break;
                case VoteResultEvent vr:
                    d["k"] = "vote"; d["vote"] = Vote(vr.Outcome); break;
                case PlayerEliminatedEvent pe:
                    d["k"] = "elim"; d["p"] = pe.Player.Value; d["sab"] = pe.WasSaboteur; break;
                case SaboteurDepartedEvent sd:
                    d["k"] = "sabLeft"; d["p"] = sd.Player.Value; break;
                default:
                    return null; // HijackRecordEvent and anything unknown stay on the server
            }
            return d;
        }

        public static Dictionary<string, object> Vote(VoteOutcome o) => new Dictionary<string, object>
        {
            ["i"] = o.MeetingIndex,
            ["tallies"] = o.Tallies.Select(kv => new[] { kv.Key.Value, kv.Value }).ToArray(),
            ["skip"] = o.SkipVotes,
            ["abstain"] = o.Abstentions,
            ["need"] = o.VotesRequired,
            ["elim"] = o.Eliminated.Value,
            ["wasSab"] = o.EliminatedWasSaboteur,
        };

        public static Dictionary<string, object> Result(MatchResult r) => new Dictionary<string, object>
        {
            ["outcome"] = r.Outcome.ToString(),
            ["reason"] = r.Reason.ToString(),
            ["ranked"] = r.Ranked,
            ["winner"] = r.WinningTeam.ToString(),
            ["saboteur"] = r.Saboteur.Value,
            ["identified"] = r.SaboteurIdentified,
            ["departed"] = r.SaboteurDeparted,
            ["tasksDone"] = r.RequiredTasksCompleted,
            ["tasks"] = r.RequiredTasks,
            ["seconds"] = r.ActiveTicks / 50,
            ["sabotageScore"] = r.SabotageScore,
            ["missions"] = r.SecretMissionResults.ToArray(),
            ["hijacks"] = r.Hijacks.Select(h => new Dictionary<string, object>
            {
                ["sab"] = h.Saboteur.Value, ["victim"] = h.Victim.Value, ["c"] = (int)h.Channel,
                ["at"] = TimeFormat.Clock(h.StartActiveTick, 50), ["end"] = h.EndReason.ToString(), ["traced"] = h.LeftTrace,
            }).ToArray(),
            ["votes"] = r.Votes.Select(Vote).ToArray(),
        };

        // ------------------------------------------------------------------ parsing helpers

        public static string Str(JsonElement e, string name, string fallback = null)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : fallback;

        public static int Int(JsonElement e, string name, int fallback = 0)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

        public static long Long(JsonElement e, string name, long fallback = 0)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long i) ? i : fallback;

        public static float Float(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? (float)d : 0f;

        public static bool Bool(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) && i != 0));

        public static string CleanName(string name)
        {
            name = (name ?? "").Trim();
            var chars = name.Where(c => !char.IsControl(c)).Take(16).ToArray();
            var s = new string(chars).Trim();
            return s.Length == 0 ? "Idiot" : s;
        }

        public static string CleanChat(string text)
        {
            text = (text ?? "").Trim();
            var chars = text.Where(c => !char.IsControl(c)).Take(160).ToArray();
            return new string(chars);
        }
    }
}
