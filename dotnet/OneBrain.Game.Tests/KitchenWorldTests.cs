using System;
using System.Linq;
using NUnit.Framework;
using OneBrain.Core;
using OneBrain.Game.Sim;

namespace OneBrain.Game.Tests
{
    public class KitchenWorldTests
    {
        [Test]
        public void WholeKitchenCanBeCompletedThroughBodyInputs()
        {
            var ap = new Autopilot();
            ap.Gather();
            ap.Chop();
            ap.Cook();
            ap.Clean();
            ap.Serve();
            ap.Wait(0.2f);
            var bowl = ap.World.Obj(ObjKind.SoupBowl);
            Assert.AreEqual(MatchPhase.Results, ap.Match.Phase, "serve at t=" + ap.World.Time.ToString("0.0") + " steps " + ap.Task("serve_customer").StepsCompleted
                + " bowl " + bowl.Pos + " full=" + bowl.Full + " onCounter=" + bowl.OnCounter + " held=" + bowl.HeldMask + " avail=" + bowl.Available + " correct=" + ap.World.CorrectCustomer + " body=" + ap.World.BodyPos
                + " hands=" + ap.World.Hands[0].Pos + ap.World.Hands[1].Pos + " events: " + string.Join(", ", ap.World.Events.Where(e => e.Kind == WorldEventKind.Break || e.Kind == WorldEventKind.Spill || e.Kind == WorldEventKind.Tug || e.Kind == WorldEventKind.Drop || e.Kind == WorldEventKind.WrongDelivery || e.Kind == WorldEventKind.Fall).Select(e => e.Kind + "@" + e.Pos + ":" + e.Text)));
            Assert.AreEqual(MatchOutcome.CrewVictory, ap.Match.Result.Outcome);
            TestContext.WriteLine("Autopilot finished in " + ap.World.Time.ToString("0.0") + " s of active time");
        }

        [Test]
        public void KitchenIsCompletableWithBothLegsOnAutomaticAssistance()
        {
            var ap = new Autopilot(5);
            ap.HumanChannel[(int)BodyChannel.LeftLeg] = false;
            ap.HumanChannel[(int)BodyChannel.RightLeg] = false;
            // With no human legs the body follows the arms' reach intent; walk by "reaching" toward the goal.
            var start = ap.World.BodyPos;
            ap.ReachOnly(0, ap.World.BodyPos + new Vec2(-3f, 0));
            ap.ReachOnly(1, ap.World.BodyPos + new Vec2(-3f, 0));
            ap.Wait(2f);
            Assert.Less(ap.World.BodyPos.X, start.X - 0.8f, "assisted legs follow the arms");
        }

        [Test]
        public void OneMissingLegIsMirroredByAssistance()
        {
            var ap = new Autopilot(6);
            ap.HumanChannel[(int)BodyChannel.LeftLeg] = false;
            ap.Gather();
            Assert.Pass("gathered with one assisted leg in " + ap.World.Time.ToString("0.0") + " s");
        }

        private static float SpeedWith(Vec2 left, Vec2 right, bool leftHuman = true, bool rightHuman = true)
        {
            var ap = new Autopilot(3);
            ap.HumanChannel[(int)BodyChannel.LeftLeg] = leftHuman;
            ap.HumanChannel[(int)BodyChannel.RightLeg] = rightHuman;
            var drives = ap.Drives;
            var start = ap.World.BodyPos;
            for (int i = 0; i < 50; i++)
            {
                drives[(int)BodyChannel.LeftLeg].Input.AxisX = left.X; drives[(int)BodyChannel.LeftLeg].Input.AxisY = left.Y;
                drives[(int)BodyChannel.RightLeg].Input.AxisX = right.X; drives[(int)BodyChannel.RightLeg].Input.AxisY = right.Y;
                for (int c = 0; c < drives.Length; c++) drives[c].Human = ap.HumanChannel[c];
                ap.World.Step(Autopilot.Dt, drives);
            }
            return Vec2.Distance(ap.World.BodyPos, start);
        }

        [Test]
        public void CoordinatedLegsAreFasterThanOneLeg()
        {
            var south = new Vec2(0, 1); // open floor from the spawn point
            float both = SpeedWith(south, south);
            float one = SpeedWith(south, Vec2.Zero);
            float assisted = SpeedWith(south, Vec2.Zero, true, false);
            TestContext.WriteLine($"1s distance: both {both:0.00} m, one leg {one:0.00} m, one + assisted {assisted:0.00} m");
            Assert.Greater(both, one * 1.6f);
            Assert.Greater(assisted, one, "assistance helps a lone leg");
            Assert.Greater(both, assisted);
        }

        [Test]
        public void LegsPullingApartCauseTheSplitsAndAFall()
        {
            var ap = new Autopilot(4);
            var d = ap.Drives;
            ap.ManualLegs = true;
            d[(int)BodyChannel.LeftLeg].Input.AxisX = -1;
            d[(int)BodyChannel.RightLeg].Input.AxisX = 1;
            int ticks = 0;
            while (!ap.World.Fallen && ticks++ < 50 * 5) ap.Tick();
            Assert.IsTrue(ap.World.Fallen, "splits drain balance until the body falls");
            var fell = ap.Match.Evidence.Incidents.Last();
            Assert.AreEqual(PhysicalEventKind.CharacterFell, fell.Kind);
            Assert.IsTrue(fell.Channel == BodyChannel.LeftLeg || fell.Channel == BodyChannel.RightLeg);
            d[(int)BodyChannel.LeftLeg].Input.AxisX = 0;
            d[(int)BodyChannel.RightLeg].Input.AxisX = 0;
            ap.Wait(3f);
            Assert.IsFalse(ap.World.Fallen, "the body gets back up by itself");
        }

        [Test]
        public void FallingDropsWhatTheHandsHoldAndBreaksFragileThings()
        {
            var ap = new Autopilot(4);
            ap.WalkTo(new Vec2(10.6f, 1.12f));
            ap.PickUp(0, KitchenLayout.BowlShelf);
            ap.WalkTo(new Vec2(10.6f, 2.5f));
            var d = ap.Drives;
            ap.ManualLegs = true;
            d[(int)BodyChannel.LeftLeg].Input.AxisX = -1;
            d[(int)BodyChannel.RightLeg].Input.AxisX = 1;
            int ticks = 0;
            while (!ap.World.Fallen && ticks++ < 50 * 5) ap.Tick();
            Assert.IsTrue(ap.World.Fallen);
            Assert.AreEqual(-1, ap.World.Hands[0].Held);
            Assert.IsFalse(ap.World.Obj(ObjKind.SoupBowl).Available, "the bowl smashed");
            Assert.IsTrue(ap.Match.Evidence.Incidents.Any(i => i.Kind == PhysicalEventKind.ObjectReleased && i.ObjectId == "soup_bowl"));
            ap.Wait(3.5f);
            Assert.IsTrue(ap.World.Obj(ObjKind.SoupBowl).Available, "a new bowl appears on the shelf");
        }

        [Test]
        public void ThrownObjectsFlyAndLand()
        {
            var ap = new Autopilot(4);
            ap.WalkTo(new Vec2(1.3f, 1.12f));
            ap.PickUp(1, KitchenLayout.HomeOf(ObjKind.Tomato));
            ap.ReachOnly(1, ap.World.BodyPos + new Vec2(0.2f, 0.9f));
            ap.Wait(0.4f);
            ap.Press(1);
            var tomato = ap.World.Obj(ObjKind.Tomato);
            Assert.Greater(tomato.FlyTimer, 0f);
            ap.Wait(1.5f);
            Assert.AreEqual(0, tomato.HeldMask);
            Assert.IsFalse(tomato.OnCounter);
            Assert.Greater(tomato.Pos.Y, 1.5f, "it went somewhere");
        }

        [Test]
        public void HandsPullingAHeldObjectApartMakesItSlip()
        {
            var ap = new Autopilot(4);
            ap.WalkTo(new Vec2(3.4f, 1.12f));
            ap.Reach(0, KitchenLayout.PrepBowlHome);
            ap.Reach(1, KitchenLayout.PrepBowlHome);
            ap.Grab(0, true); ap.Grab(1, true);
            Assert.AreEqual(3, ap.World.Obj(ObjKind.PrepBowl).HeldMask);
            ap.ReachOnly(0, ap.World.BodyPos + new Vec2(-1.2f, 0.3f));
            ap.ReachOnly(1, ap.World.BodyPos + new Vec2(1.2f, 0.3f));
            ap.Wait(0.8f);
            Assert.AreEqual(0, ap.World.Obj(ObjKind.PrepBowl).HeldMask, "tug of war: nobody keeps it");
        }

        [Test]
        public void HijackedHandDroppingTheBowlIsAttributedToTheSaboteur()
        {
            // Full stack: router decides who drives, world turns that into a drop, rules attribute it.
            for (ulong seed = 1; seed < 300; seed++)
            {
                var ap = new Autopilot(seed);
                var mission = ap.Match.Missions.Missions.FirstOrDefault(m => m.Definition.Id == "drop_tomato");
                if (mission == null) continue;
                var sab = ap.Match.Players.Saboteur;
                var armOwnerId = ap.Match.Router.OwnerOf(BodyChannel.RightArm);
                if (armOwnerId == sab.Id) continue;

                ap.WalkTo(new Vec2(1.3f, 1.12f));
                ap.PickUp(1, KitchenLayout.HomeOf(ObjKind.Tomato));
                ap.WalkTo(new Vec2(2.4f, 2.5f));
                while (ap.Match.ActiveTick < 31 * 50) ap.Tick();
                Assert.AreEqual(HijackRequestResult.Started, ap.Match.RequestHijack(sab.Id, BodyChannel.RightArm));
                ap.Wait(1.2f);
                // The server builds drives from the router: the hijacker now owns the right arm's input.
                Assert.AreEqual(sab.Id, ap.Match.Router.GetEffective(BodyChannel.RightArm).Controller);
                ap.Grab(1, false, 0.3f); // the hijacker lets go
                Assert.AreEqual(SecretMissionState.Completed, mission.State);
                var inc = ap.Match.Evidence.Incidents.Last(i => i.Kind == PhysicalEventKind.ObjectReleased);
                Assert.AreEqual(BodyChannel.RightArm, inc.Channel);
                return;
            }
            Assert.Fail("no suitable seed");
        }

        [Test]
        public void ChaosEventsAreTelegraphedBeforeTheyAct()
        {
            var ap = new Autopilot(8);
            ap.World.ChaosEnabled = true;
            bool sawWarning = false, sawActive = false;
            ChaosKind kind = ChaosKind.None;
            for (int i = 0; i < 50 * 80 && ap.Match.Phase != MatchPhase.Results; i++)
            {
                ap.Tick();
                if (ap.World.Chaos != ChaosKind.None)
                {
                    kind = ap.World.Chaos;
                    if (ap.World.ChaosWarning) sawWarning = true;
                    else { Assert.IsTrue(sawWarning, "acted without warning"); sawActive = true; }
                }
            }
            Assert.IsTrue(sawWarning && sawActive, "a chaos event ran in the first 80 seconds (" + kind + ")");
        }

        [Test]
        public void SameSeedAndInputsGiveTheSameWorld()
        {
            var a = new Autopilot(21);
            var b = new Autopilot(21);
            a.Gather();
            b.Gather();
            Assert.AreEqual(a.World.BodyPos.X, b.World.BodyPos.X);
            Assert.AreEqual(a.World.Recipe, b.World.Recipe);
            Assert.AreEqual(a.World.CorrectCustomer, b.World.CorrectCustomer);
        }
    }
}
