using System;
using System.Collections.Generic;
using System.Linq;
using OneBrain.Core;

namespace OneBrain.Sim
{
    /// <summary>
    /// Headless narrated match. Stands in for the Unity physics layer by reporting scripted
    /// physical facts (steps achieved, objects dropped) to the real rules engine, then prints
    /// what each player's client would be allowed to see. No physics is simulated here.
    /// Usage: dotnet run --project dotnet/OneBrain.Sim [seed]
    /// </summary>
    internal static class Program
    {
        private static MatchController _m;
        private static int _printed;

        private static int Main(string[] args)
        {
            ulong seed = args.Length > 0 && ulong.TryParse(args[0], out var s) ? s : 7UL;
            var names = new[] { "Asha", "Bo", "Chidi", "Dana" };
            var slots = names.Select((n, i) => new PlayerSlot(new PlayerId(i), n)).ToList();
            _m = new MatchController(new BalanceConfig(), KitchenCatastrophe.Create(), slots, seed);

            Header("ONE BRAIN, MANY IDIOTS - headless rules simulation (seed " + seed + ")");
            foreach (var p in _m.Players.All) _m.ReportClientLoaded(p.Id);
            RunUntil(() => _m.Phase == MatchPhase.Gameplay);
            Flush();

            var sab = _m.Players.Saboteur;
            var crew = _m.Players.All.Where(p => p != sab).ToList();
            var arm = crew.FirstOrDefault(p => p.AssignedChannels.Any(BodyChannels.IsArm)) ?? crew[0];
            var armChannel = arm.AssignedChannels.First();

            Say("The crew starts gathering ingredients.");
            Step("gather_ingredients", 0);
            RunSeconds(12);
            Step("gather_ingredients", 1);
            RunUntilActive(41);

            Say(Name(arm) + " (" + BodyChannels.DisplayName(armChannel) + ") is carrying the onion... Someone secretly takes over that hand.");
            var r = _m.RequestHijack(sab.Id, armChannel);
            Say("  [server] hijack request -> " + r);
            RunSeconds(1.5f);
            _m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectReleased, Channel = armChannel, ObjectId = "onion", ObjectTag = "ingredient" });
            Say("The onion flies across the kitchen.");
            RunSeconds(10);
            Step("gather_ingredients", 2);
            Step("clean_station", 0);
            Step("clean_station", 1);
            Step("clean_station", 2);
            Step("chop_vegetables", 0);

            RunUntil(() => _m.Phase == MatchPhase.Voting);
            Say("Discussion: everyone saw the " + BodyChannels.DisplayName(armChannel) + " drop the onion. " + Name(arm) + " insists it wasn't them. The table is not convinced.");
            foreach (var p in _m.Players.All)
                if (p.Id != arm.Id) Vote(p, arm.Id);
            Vote(arm, sab.Id);
            RunUntil(() => _m.Phase == MatchPhase.Gameplay);

            var helper = crew.First(p => p.Id != arm.Id);
            Say(Name(helper) + " picks up the abandoned " + BodyChannels.DisplayName(armChannel) + ": " + _m.RequestPilot(helper.Id, armChannel));
            Step("chop_vegetables", 1);
            Step("chop_vegetables", 2);
            Step("cook_soup", 0);
            Step("cook_soup", 1);

            RunUntilActive(200);
            var victim2 = crew.First(p => !p.Eliminated && p.Id != helper.Id);
            var ch2 = victim2.AssignedChannels.First();
            Say("While the soup simmers, " + Name(victim2) + "'s " + BodyChannels.DisplayName(ch2) + " suddenly knocks the pot off the stove.");
            Say("  [server] hijack request -> " + _m.RequestHijack(sab.Id, ch2));
            RunSeconds(1.2f);
            _m.ReportPhysicalEvent(new PhysicalEvent { Kind = PhysicalEventKind.ObjectSpilled, Channel = ch2, ObjectId = "soup_pot", ObjectTag = "soup_pot" });
            _m.ReportTaskSetback("cook_soup");
            Say("Soup everywhere. The cook_soup task rolls back to its checkpoint (dial already set).");
            RunSeconds(8);
            Step("cook_soup", 2);

            RunUntil(() => _m.Phase == MatchPhase.Voting);
            Say("Discussion: " + Name(arm) + " (spectating, innocent) can't talk to the table. " + Name(victim2) + " privately knows they were overridden, and the trace list keeps pointing at " + Name(sab) + ".");
            foreach (var p in _m.Players.All.Where(p => p.IsActive && p.Id != sab.Id)) Vote(p, sab.Id);
            Vote(sab, victim2.Id);
            RunUntil(() => _m.Phase == MatchPhase.Gameplay);

            Say("The saboteur is gone, but the soup still has to reach the customer.");
            Step("serve_customer", 0);
            Step("serve_customer", 1);
            Step("serve_customer", 2);
            RunUntil(() => _m.Phase == MatchPhase.Results);
            Flush();

            Header("WHAT EACH CLIENT WAS ALLOWED TO SEE (private events only)");
            foreach (var p in _m.Players.All)
            {
                Console.WriteLine("  " + Name(p) + ":");
                foreach (var e in _m.Log.All.Where(e => e.Audience.Kind == AudienceKind.Player && e.Audience.Player == p.Id))
                    Console.WriteLine("     " + Clock(e.ActiveTick) + "  " + e.Describe());
            }

            Header("RESULTS");
            var res = _m.Result;
            Console.WriteLine("  " + res);
            Console.WriteLine("  The Saboteur was " + Name(_m.Players.Get(res.Saboteur)));
            foreach (var h in res.Hijacks) Console.WriteLine("  Hijack: " + Name(_m.Players.Get(h.Saboteur)) + " took " + Name(_m.Players.Get(h.Victim)) + "'s " + BodyChannels.DisplayName(h.Channel) + " at " + Clock(h.StartActiveTick) + (h.LeftTrace ? " (left a trace)" : " (no trace)"));
            foreach (var mres in res.SecretMissionResults) Console.WriteLine("  Secret mission " + mres);
            Console.WriteLine();
            Console.WriteLine("Simulated " + res.ServerTicks + " server ticks (" + res.ActiveTicks / _m.Config.TickRate + " s of active mission time). No physics was simulated: steps and incidents above are scripted facts.");
            return 0;
        }

        // ------------------------------------------------------------------ helpers

        private static string Name(PlayerSession p) => p.DisplayName;
        private static string Clock(int ticks) => TimeFormat.Clock(ticks, _m.Config.TickRate);

        private static void Step(string task, int index)
        {
            RunUntil(() => _m.Phase == MatchPhase.Gameplay && _m.Tasks.Get(task).State != TaskState.Locked && _m.Tasks.Get(task).State != TaskState.Recovery);
            var r = _m.ReportTaskStep(task, index);
            if (r != TaskReportResult.Accepted) Say("  [server] step rejected: " + task + "#" + index + " " + r);
            RunSeconds(4);
        }

        private static void Vote(PlayerSession voter, PlayerId target)
        {
            var r = _m.SubmitVote(voter.Id, VoteChoice.Against(target));
            if (r != VoteSubmitResult.Accepted) Say("  [server] " + voter.DisplayName + "'s vote rejected: " + r);
        }

        private static void RunSeconds(float seconds) { for (int i = 0, n = _m.Config.ToTicks(seconds); i < n && _m.Phase != MatchPhase.Results; i++) _m.Tick(); Flush(); }
        private static void RunUntilActive(float seconds) => RunUntil(() => _m.ActiveTick >= _m.Config.ToTicks(seconds) && _m.Phase == MatchPhase.Gameplay);

        private static void RunUntil(Func<bool> condition)
        {
            int guard = 0;
            while (!condition() && _m.Phase != MatchPhase.Results && guard++ < 1_000_000) _m.Tick();
            Flush();
        }

        private static void Say(string text) { Flush(); Console.WriteLine("  " + Clock(_m.ActiveTick) + "  >> " + text); }

        /// <summary>Prints new public events the way every client would see them.</summary>
        private static void Flush()
        {
            var log = _m.Log.All;
            for (; _printed < log.Count; _printed++)
            {
                var e = log[_printed];
                if (e.Audience.Kind != AudienceKind.Everyone) continue;
                switch (e)
                {
                    case PhaseChangedEvent pc when pc.Phase == MatchPhase.Gameplay || pc.Phase == MatchPhase.Results:
                    case TaskStateChangedEvent:
                    case PlayerEliminatedEvent:
                    case ChannelPilotChangedEvent:
                    case VoteResultEvent:
                    case ChannelAssignmentsPublishedEvent:
                        Console.WriteLine("  " + Clock(e.ActiveTick) + "  " + Display(e));
                        break;
                    case PhaseChangedEvent pc when pc.Phase == MatchPhase.Discussion:
                        Console.WriteLine();
                        Console.WriteLine("  " + Clock(e.ActiveTick) + "  ===== EMERGENCY KITCHEN MEETING =====");
                        break;
                    case MeetingBoardEvent b:
                        Console.WriteLine("           Incident board (" + b.VotesRequired + " of " + b.EligibleVoters.Count + " votes needed to remove someone):");
                        foreach (var i in b.Incidents) Console.WriteLine("             - " + i.Describe(_m.Config.TickRate));
                        foreach (var t in b.Traces) Console.WriteLine("             - Interference trace near " + Clock(t.ApproxActiveTick) + ": originated from one of " + string.Join(", ", t.Candidates.Select(c => _m.Players.Get(c).DisplayName)));
                        if (b.Incidents.Count == 0 && b.Traces.Count == 0) Console.WriteLine("             (nothing reported)");
                        break;
                }
            }
        }

        private static string Display(GameEvent e)
        {
            switch (e)
            {
                case ChannelAssignmentsPublishedEvent a:
                    return "Body assignments: " + string.Join(", ", a.Owners.Select(kv => BodyChannels.DisplayName(kv.Key) + "=" + (kv.Value.IsValid ? _m.Players.Get(kv.Value).DisplayName : "auto")));
                case VoteResultEvent v:
                    var o = v.Outcome;
                    return "Votes: " + string.Join(", ", o.Tallies.Where(t => t.Value > 0).Select(t => _m.Players.Get(t.Key).DisplayName + " " + t.Value)) + ", skip " + o.SkipVotes + ", abstain " + o.Abstentions + " -> " + (o.Eliminated.IsValid ? _m.Players.Get(o.Eliminated).DisplayName + " removed" : "nobody removed");
                case PlayerEliminatedEvent pe:
                    return _m.Players.Get(pe.Player).DisplayName + " was " + (pe.WasSaboteur ? "THE SABOTEUR!" : "innocent. The Saboteur is still among you.");
                case ChannelPilotChangedEvent cp:
                    return BodyChannels.DisplayName(cp.Channel) + " -> " + (cp.Pilot.IsValid ? "piloted by " + _m.Players.Get(cp.Pilot).DisplayName : "automatic assistance");
                default:
                    return e.Describe();
            }
        }

        private static void Header(string text)
        {
            Console.WriteLine();
            Console.WriteLine(text);
            Console.WriteLine(new string('-', text.Length));
        }
    }
}
