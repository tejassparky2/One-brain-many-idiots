using System.Collections.Generic;
using System.Linq;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Game.Rooms
{
    /// <summary>
    /// Seat-filler behaviour so small groups (or one person testing) can play. Crew bots never touch
    /// the body: their channels are vacant and teammates can pilot them. A Saboteur bot hijacks now
    /// and then and makes the stolen limb misbehave. Bots follow the humans' vote.
    /// </summary>
    public sealed class BotBrain
    {
        private readonly DeterministicRandom _rng;
        private uint _seq;
        private int _nextHijackTick = -1;
        private int _votedInMeeting = -1;

        public BotBrain(ulong seed) { _rng = new DeterministicRandom(seed); }

        public void Act(PlayerSession bot, MatchController m, KitchenWorld world)
        {
            if (!bot.IsActive) return;
            if (m.Phase == MatchPhase.Voting) Vote(bot, m);
            if (m.Phase != MatchPhase.Gameplay || bot.ServerRole != Role.Saboteur) return;

            var active = m.Hijack.Active;
            if (active != null && active.Saboteur == bot.Id)
            {
                Misbehave(bot, m, world, active.Channel);
                return;
            }

            if (_nextHijackTick < 0) _nextHijackTick = m.ActiveTick + m.Config.ToTicks(10f + (float)_rng.NextDouble() * 25f);
            if (m.ActiveTick < _nextHijackTick || m.Hijack.Charges <= 0) return;

            var targets = BodyChannels.All.Where(c =>
            {
                var e = m.Router.GetEffective(c);
                return (e.Source == ControlSource.Owner || e.Source == ControlSource.Pilot) && e.Controller != bot.Id;
            }).ToList();
            if (targets.Count == 0) return;
            // Prefer a hand that is holding something: maximum chaos.
            var holding = targets.Where(c => BodyChannels.IsArm(c) && world != null && world.Hands[c == BodyChannel.LeftArm ? 0 : 1].Held >= 0).ToList();
            var pick = holding.Count > 0 ? holding[_rng.NextInt(holding.Count)] : targets[_rng.NextInt(targets.Count)];
            var r = m.RequestHijack(bot.Id, pick);
            _nextHijackTick = m.ActiveTick + m.Config.ToTicks(r == HijackRequestResult.Started ? 25f + (float)_rng.NextDouble() * 40f : 3f);
        }

        private void Misbehave(PlayerSession bot, MatchController m, KitchenWorld world, BodyChannel c)
        {
            var p = new InputPacket { Sender = bot.Id, Epoch = bot.SessionEpoch, Sequence = ++_seq, Channel = c };
            float t = m.ActiveTick * 0.02f;
            if (BodyChannels.IsArm(c))
            {
                // Swing wide and let go.
                p.AxisX = (float)System.Math.Cos(t * 3);
                p.AxisY = (float)System.Math.Sin(t * 3);
                p.Grab = false;
            }
            else if (BodyChannels.IsLeg(c) && world != null)
            {
                var away = world.BodyVel.LengthSq > 0.1f ? -world.BodyVel.Normalized : Vec2.FromAngle(t);
                p.AxisX = away.X;
                p.AxisY = away.Y;
                p.Action = (m.ActiveTick / 20) % 2 == 0;
            }
            else
            {
                p.AxisX = (float)System.Math.Cos(t * 5);
                p.AxisY = (float)System.Math.Sin(t * 5);
            }
            m.SubmitInput(p);
        }

        private void Vote(PlayerSession bot, MatchController m)
        {
            if (_votedInMeeting == m.Voting.MeetingIndex) return;
            if (m.ServerTick < m.PhaseEndsAtServerTick - m.Config.ToTicks(m.Config.VotingSeconds * 0.4f)) return; // let humans go first
            _votedInMeeting = m.Voting.MeetingIndex;

            // Follow the humans' most common accusation; never vote for yourself.
            var latest = new Dictionary<PlayerId, VoteChoice>();
            foreach (var e in m.Log.OfType<VoteAcknowledgedEvent>())
            {
                if (e.ServerTick < m.PhaseEndsAtServerTick - m.Config.ToTicks(m.Config.VotingSeconds)) continue; // earlier meetings
                if (!m.Players.TryGet(e.Audience.Player, out var voter) || voter.IsBot) continue;
                latest[voter.Id] = e.Choice;
            }
            var counts = new Dictionary<PlayerId, int>();
            foreach (var c in latest.Values)
            {
                if (c.IsSkip) continue;
                counts.TryGetValue(c.Target, out int n);
                counts[c.Target] = n + 1;
            }
            var choice = VoteChoice.Skip;
            if (counts.Count > 0)
            {
                var top = counts.OrderByDescending(kv => kv.Value).First().Key;
                if (top != bot.Id) choice = VoteChoice.Against(top);
                else if (bot.ServerRole == Role.Saboteur)
                {
                    var others = m.Voting.Candidates.Where(c => c != bot.Id).ToList();
                    if (others.Count > 0) choice = VoteChoice.Against(others[_rng.NextInt(others.Count)]);
                }
            }
            m.SubmitVote(bot.Id, choice);
        }
    }
}
