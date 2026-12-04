using System;
using System.Collections.Generic;
using NUnit.Framework;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Game.Tests
{
    /// <summary>
    /// Plays the kitchen through body-channel intents only (the same inputs a player sends),
    /// against a real MatchController. If this can finish every task, the level is completable
    /// through the physics; it says nothing about how hard it is for humans.
    /// </summary>
    internal sealed class Autopilot
    {
        public readonly MatchController Match;
        public KitchenWorld World;
        public readonly ChannelDrive[] Drives = new ChannelDrive[BodyChannels.Count];
        public readonly bool[] HumanChannel = new bool[BodyChannels.Count];
        private readonly Vec2?[] _reach = new Vec2?[2];
        private readonly Queue<Vec2> _path = new Queue<Vec2>();
        public int Ticks;
        /// <summary>When true, the test sets leg inputs itself.</summary>
        public bool ManualLegs;
        public const float Dt = 0.02f;

        public Autopilot(ulong seed = 11, int players = 4, BalanceConfig config = null)
        {
            var slots = new List<PlayerSlot>();
            for (int i = 0; i < players; i++) slots.Add(new PlayerSlot(new PlayerId(i), "P" + i));
            Match = new MatchController(config ?? new BalanceConfig(), KitchenCatastrophe.Create(), slots, seed);
            foreach (var p in Match.Players.All) Match.ReportClientLoaded(p.Id);
            while (Match.Phase != MatchPhase.Gameplay) Match.Tick();
            World = new KitchenWorld(new MatchBridge(Match), seed) { ChaosEnabled = false };
            foreach (var ch in BodyChannels.All) HumanChannel[(int)ch] = Match.Router.OwnerOf(ch).IsValid;
        }

        public void Tick()
        {
            if (Match.Phase == MatchPhase.Voting)
                foreach (var p in Match.Players.All) Match.SubmitVote(p.Id, VoteChoice.Skip);
            Match.Tick();
            if (Match.Phase == MatchPhase.Gameplay)
            {
                Steer();
                for (int c = 0; c < Drives.Length; c++) Drives[c].Human = HumanChannel[c];
                World.Step(Dt, Drives);
            }
            Ticks++;
            if (Ticks > 60 * 60 * 50) Assert.Fail("autopilot runaway");
        }

        public void Wait(float seconds) { for (int i = 0; i < (int)(seconds / Dt); i++) Tick(); }

        private void Steer()
        {
            // legs
            Vec2 leg = Vec2.Zero;
            while (_path.Count > 0)
            {
                var target = _path.Peek();
                var d = target - World.BodyPos;
                if (d.Length < 0.1f) { _path.Dequeue(); continue; }
                float mag = Math.Clamp(d.Length * 1.6f, 0.25f, 1f);
                leg = d.Normalized * mag;
                break;
            }
            if (!ManualLegs)
            {
                Set(BodyChannel.LeftLeg, leg);
                Set(BodyChannel.RightLeg, leg);
            }

            // arms: recompute the axis every tick because shoulders move with the body
            for (int i = 0; i < 2; i++)
            {
                var ch = i == 0 ? BodyChannel.LeftArm : BodyChannel.RightArm;
                if (_reach[i].HasValue)
                {
                    var axis = (_reach[i].Value - World.Shoulder(i)) / KitchenWorld.Reach;
                    Set(ch, axis.ClampLength(1f));
                }
                else Set(ch, Vec2.Zero);
            }
        }

        private void Set(BodyChannel ch, Vec2 axis)
        {
            Drives[(int)ch].Input.AxisX = axis.X;
            Drives[(int)ch].Input.AxisY = axis.Y;
        }

        public void WalkTo(params Vec2[] waypoints)
        {
            ArmsRest();
            foreach (var w in waypoints) _path.Enqueue(w);
            int guard = 0;
            while ((_path.Count > 0 || World.BodyVel.Length > 0.05f) && Match.Phase != MatchPhase.Results)
            {
                Tick();
                if (++guard > 50 * 40) Assert.Fail("could not reach " + waypoints[waypoints.Length - 1] + ", stuck at " + World.BodyPos);
            }
        }

        public void ArmsRest() { _reach[0] = null; _reach[1] = null; }

        public void Reach(int hand, Vec2 target, float settle = 0.6f)
        {
            _reach[hand] = target;
            Wait(settle);
        }

        public void ReachOnly(int hand, Vec2 target) => _reach[hand] = target;

        public void Grab(int hand, bool on, float settle = 0.1f)
        {
            Drives[hand == 0 ? (int)BodyChannel.LeftArm : (int)BodyChannel.RightArm].Input.Grab = on;
            Wait(settle);
        }

        public void Press(int hand)
        {
            int c = hand == 0 ? (int)BodyChannel.LeftArm : (int)BodyChannel.RightArm;
            Drives[c].Input.Action = true;
            Tick();
            Drives[c].Input.Action = false;
            Wait(0.08f);
        }

        public void PickUp(int hand, Vec2 at)
        {
            Reach(hand, at);
            Grab(hand, true, 0.15f);
            Assert.GreaterOrEqual(World.Hands[hand].Held, 0, "hand " + hand + " failed to grab at " + at + ", hand at " + World.Hands[hand].Pos + " body " + World.BodyPos);
            _reach[hand] = null;
            Wait(0.3f);
        }

        public void PutDown(int hand, Vec2 at)
        {
            Reach(hand, at);
            Grab(hand, false, 0.15f);
            _reach[hand] = null;
            Wait(0.2f);
        }

        public TaskRuntime Task(string id) => Match.Tasks.Get(id);

        public void AssertTask(string id, TaskState state)
            => Assert.AreEqual(state, Task(id).State, id + " steps " + Task(id).StepsCompleted + " at t=" + World.Time.ToString("0.0"));

        // ----------------------------------------------------------------- the full recipe

        public void Gather()
        {
            WalkTo(new Vec2(1.3f, 1.12f));
            PickUp(1, KitchenLayout.HomeOf(ObjKind.Tomato));
            PickUp(0, KitchenLayout.HomeOf(ObjKind.Carrot));
            WalkTo(new Vec2(3.4f, 1.12f));
            PutDown(1, KitchenLayout.PrepBowlHome);
            PutDown(0, KitchenLayout.PrepBowlHome);
            WalkTo(new Vec2(1.8f, 1.12f));
            PickUp(1, KitchenLayout.HomeOf(ObjKind.Onion));
            WalkTo(new Vec2(3.4f, 1.12f));
            PutDown(1, KitchenLayout.PrepBowlHome);
            AssertTask("gather_ingredients", TaskState.Completed);
        }

        public void Chop()
        {
            PickUp(1, KitchenLayout.PrepBowlHome);
            WalkTo(new Vec2(6.4f, 1.12f));
            PutDown(1, KitchenLayout.ChoppingBoard);
            Wait(0.1f);
            Assert.AreEqual(1, Task("chop_vegetables").StepsCompleted, "bowl on board");
            WalkTo(new Vec2(5.1f, 1.12f));
            PickUp(1, KitchenLayout.KnifeHome);
            WalkTo(new Vec2(6.4f, 1.12f));
            Reach(0, KitchenLayout.ChoppingBoard);
            Grab(0, true, 0.2f);
            Assert.AreEqual(2, Task("chop_vegetables").StepsCompleted, "steadied");
            Reach(1, KitchenLayout.ChoppingBoard + new Vec2(0.1f, 0.05f));
            for (int i = 0; i < KitchenWorld.ChopsNeeded; i++) Press(1);
            AssertTask("chop_vegetables", TaskState.Completed);
            Grab(0, false);
            PutDown(1, new Vec2(7.0f, 0.4f)); // knife back on the counter
        }

        public void Cook()
        {
            PickUp(1, KitchenLayout.ChoppingBoard);
            WalkTo(new Vec2(8.4f, 1.12f));
            Reach(1, KitchenLayout.Stove + new Vec2(-0.2f, 0.05f));
            Press(1);
            Assert.AreEqual(1, Task("cook_soup").StepsCompleted, "tipped");
            PutDown(1, new Vec2(8.95f, 0.45f)); // empty prep bowl aside
            Reach(0, KitchenLayout.StoveDial);
            int guard = 0;
            while (World.Dial != World.Recipe && guard++ < 10) Press(0);
            Wait(1.5f);
            Assert.AreEqual(2, Task("cook_soup").StepsCompleted, "dial set");
            ArmsRest();
            Wait(0.4f);
            WalkTo(new Vec2(8.9f, 1.12f));
            PickUp(1, KitchenLayout.LadleHome);
            WalkTo(new Vec2(8.4f, 1.12f));
            float a = 0;
            guard = 0;
            while (Task("cook_soup").State != TaskState.Completed && guard++ < 50 * 15)
            {
                a += 0.12f;
                ReachOnly(1, KitchenLayout.Stove + Vec2.FromAngle(a) * 0.22f);
                Tick();
            }
            AssertTask("cook_soup", TaskState.Completed);
            PutDown(1, KitchenLayout.LadleHome);
            ArmsRest();
            Wait(0.3f);
        }

        public void Clean()
        {
            WalkTo(new Vec2(3.5f, 2.5f), new Vec2(1.2f, 6.88f));
            PickUp(1, KitchenLayout.SpongeHome);
            WalkTo(new Vec2(3.2f, 5.6f), new Vec2(5.9f, 4.97f));
            int guard = 0;
            while (Task("clean_station").StepsCompleted < 2 && guard++ < 50 * 10)
            {
                ReachOnly(1, KitchenLayout.GreaseSpot + new Vec2((guard / 12) % 2 == 0 ? -0.3f : 0.3f, 0));
                Tick();
            }
            Assert.AreEqual(2, Task("clean_station").StepsCompleted, "wiped");
            ArmsRest();
            Wait(0.3f);
            WalkTo(new Vec2(3.4f, 5.6f), new Vec2(2.3f, 6.88f));
            PutDown(1, KitchenLayout.SinkBasin);
            AssertTask("clean_station", TaskState.Completed);
        }

        public void Serve()
        {
            int guard = 0;
            while (Task("serve_customer").State == TaskState.Locked && guard++ < 50 * 400) Tick();
            AssertTask("serve_customer", TaskState.Available);

            WalkTo(new Vec2(3.4f, 2.5f), new Vec2(10.6f, 1.12f));
            PickUp(0, KitchenLayout.BowlShelf);
            WalkTo(new Vec2(8.6f, 1.12f));
            PutDown(0, new Vec2(8.15f, 0.45f));
            PickUp(1, KitchenLayout.LadleHome);
            Reach(1, KitchenLayout.Stove + new Vec2(0.05f, 0.05f));
            Press(1);
            AssertTask("serve_customer", TaskState.InProgress);
            PutDown(1, KitchenLayout.LadleHome); // ladle down
            WalkTo(new Vec2(8.15f, 1.12f));

            var bowlAt = World.Obj(ObjKind.SoupBowl).Pos;
            Reach(0, bowlAt, 0.3f);
            Reach(1, bowlAt, 0.5f);
            Grab(0, true, 0.05f);
            Grab(1, true, 0.2f);
            Assert.AreEqual(3, World.Obj(ObjKind.SoupBowl).HeldMask, "two-handed carry");
            _reach[0] = null; _reach[1] = null;
            var customer = World.CorrectCustomer == 0 ? KitchenLayout.CustomerA : KitchenLayout.CustomerB;
            WalkTo(new Vec2(8.7f, 4f), new Vec2(customer.X, 6.88f));
            ArmsRestKeepHolding();
            Reach(0, customer, 0.2f);
            Reach(1, customer, 0.6f);
            Grab(0, false, 0.05f);
            Grab(1, false, 0.3f);
        }

        private void ArmsRestKeepHolding() { _reach[0] = null; _reach[1] = null; }
    }
}
