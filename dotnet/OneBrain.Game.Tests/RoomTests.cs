using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using OneBrain.Core;
using OneBrain.Game.Rooms;

namespace OneBrain.Game.Tests
{
    internal sealed class FakeConnection : IClientConnection
    {
        private static int _next;
        public int ConnectionId { get; } = ++_next;
        public readonly List<string> Received = new List<string>();
        public bool Closed;
        public void Send(string json) { lock (Received) Received.Add(json); }
        public void Close() { Closed = true; }

        public IEnumerable<JsonElement> Of(string type)
        {
            foreach (var s in Received.ToList())
            {
                var e = JsonDocument.Parse(s).RootElement;
                if (e.GetProperty("t").GetString() == type) yield return e;
            }
        }

        public JsonElement Last(string type) => Of(type).Last();
        public int You => Last("joined").GetProperty("you").GetInt32();
    }

    public class RoomTests
    {
        private GameServer _server;
        private GameRoom _room;

        private FakeConnection Create(string name)
        {
            var c = new FakeConnection();
            _server.OnMessage(c, "{\"t\":\"create\",\"name\":\"" + name + "\"}");
            _server.TickAll();
            _room = _server.FindRoom(c.Last("joined").GetProperty("code").GetString());
            return c;
        }

        private FakeConnection Join(string name)
        {
            var c = new FakeConnection();
            _server.OnMessage(c, "{\"t\":\"join\",\"code\":\"" + _room.Code + "\",\"name\":\"" + name + "\"}");
            _server.TickAll();
            return c;
        }

        private void Say(FakeConnection c, string json) { _server.OnMessage(c, json); }

        private void Run(int ticks) { for (int i = 0; i < ticks; i++) _server.TickAll(); }

        private void RunUntil(System.Func<bool> done, int maxTicks = 50 * 600)
        {
            for (int i = 0; i < maxTicks && !done(); i++) _server.TickAll();
            Assert.IsTrue(done(), "condition not reached in time");
        }

        [SetUp]
        public void SetUp() { _server = new GameServer(seed: 1234) { ForcedLength = MatchLength.Turbo }; }

        [Test]
        public void OneHumanWithBotsPlaysAWholeMatchAndReturnsToTheLobby()
        {
            var host = Create("Alice");
            for (int i = 0; i < 3; i++) Say(host, "{\"t\":\"addBot\"}");
            Run(1);
            Assert.AreEqual(4, host.Last("lobby").GetProperty("seats").GetArrayLength());
            Assert.AreEqual(JsonValueKind.Null, host.Last("lobby").GetProperty("canStart").ValueKind);

            Say(host, "{\"t\":\"start\"}");
            Run(1);
            Assert.IsTrue(_room.InMatch);
            Assert.AreEqual(1, host.Of("match").Count());
            Say(host, "{\"t\":\"loaded\"}");
            RunUntil(() => !_room.InMatch);

            var results = host.Last("results");
            Assert.AreNotEqual(JsonValueKind.Null, results.GetProperty("result").ValueKind);
            Assert.AreEqual(4, results.GetProperty("players").GetArrayLength());
            Assert.IsTrue(results.GetProperty("players").EnumerateArray().All(p => p.GetProperty("role").ValueKind == JsonValueKind.String), "roles revealed at the end");
            Assert.Greater(host.Of("s").Count(), 100, "snapshots streamed");
            Run(1);
            Assert.IsFalse(host.Last("lobby").GetProperty("inMatch").GetBoolean());
        }

        [Test]
        public void CrewClientsNeverReceiveSaboteurInformationBeforeResults()
        {
            var conns = new List<FakeConnection> { Create("A"), Join("B"), Join("C"), Join("D") };
            foreach (var c in conns.Skip(1)) Say(c, "{\"t\":\"ready\",\"on\":true}");
            Run(1);
            Say(conns[0], "{\"t\":\"start\"}");
            Run(1);
            foreach (var c in conns) Say(c, "{\"t\":\"loaded\"}");
            RunUntil(() => _room.Match.Phase == MatchPhase.Gameplay);

            var sab = _room.Match.Players.Saboteur;
            var sabConn = conns.First(c => c.You == sab.Id.Value);
            // Hijack whoever owns the right arm (protection is 2 s in Turbo).
            Run(50 * 3);
            var victimChannel = BodyChannels.All.First(ch => _room.Match.Router.OwnerOf(ch).IsValid && _room.Match.Router.OwnerOf(ch) != sab.Id);
            Say(sabConn, "{\"t\":\"hijack\",\"c\":" + (int)victimChannel + "}");
            Run(2);
            Assert.AreEqual("Started", sabConn.Last("hijackResult").GetProperty("r").GetString());
            Run(20);
            Assert.IsTrue(sabConn.Of("s").Last().TryGetProperty("sab", out _), "the saboteur gets their private HUD");
            Assert.IsTrue(sabConn.Of("s").Last().GetProperty("my").EnumerateArray().Any(e => e.GetInt32() == (int)victimChannel), "the hijacker drives the stolen channel");
            RunUntil(() => !_room.InMatch);

            foreach (var c in conns.Where(c => c != sabConn))
            {
                foreach (var raw in c.Received.TakeWhile(r => !r.Contains("\"t\":\"results\"")))
                {
                    var e = JsonDocument.Parse(raw).RootElement;
                    string t = e.GetProperty("t").GetString();
                    Assert.IsFalse(t == "s" && e.TryGetProperty("sab", out _), "snapshot leaked saboteur HUD");
                    Assert.IsFalse(t == "hijackResult", "crew never sees hijack results");
                    if (t == "ev")
                    {
                        string k = e.GetProperty("k").GetString();
                        Assert.AreNotEqual("hijack", k, "hijack status leaked");
                        Assert.AreNotEqual("mission", k, "secret mission leaked");
                        if (k == "brief") Assert.AreEqual("Crew", e.GetProperty("role").GetString());
                        if (k == "phase" || k == "assign" || k == "board") Assert.IsFalse(raw.Contains("Saboteur\""), raw);
                    }
                    if (t == "match") Assert.IsTrue(e.GetProperty("players").EnumerateArray().All(p => p.GetProperty("role").ValueKind == JsonValueKind.Null));
                }
            }
            Assert.IsTrue(sabConn.Of("ev").Any(e => e.GetProperty("k").GetString() == "brief" && e.GetProperty("role").GetString() == "Saboteur"));
        }

        [Test]
        public void LegInputsFromTwoPlayersWalkTheBody()
        {
            var conns = new List<FakeConnection> { Create("A"), Join("B"), Join("C"), Join("D") };
            foreach (var c in conns.Skip(1)) Say(c, "{\"t\":\"ready\",\"on\":true}");
            Say(conns[0], "{\"t\":\"settings\",\"chaos\":false}");
            Say(conns[0], "{\"t\":\"start\"}");
            Run(1);
            foreach (var c in conns) Say(c, "{\"t\":\"loaded\"}");
            RunUntil(() => _room.Match.Phase == MatchPhase.Gameplay);
            Run(2);
            var start = _room.World.BodyPos;
            for (int i = 0; i < 50; i++)
            {
                foreach (var leg in new[] { BodyChannel.LeftLeg, BodyChannel.RightLeg })
                {
                    var owner = conns.First(c => c.You == _room.Match.Router.OwnerOf(leg).Value);
                    Say(owner, "{\"t\":\"in\",\"c\":" + (int)leg + ",\"x\":0,\"y\":1,\"g\":false,\"a\":false}");
                }
                Run(1);
            }
            Assert.Greater(_room.World.BodyPos.Y - start.Y, 1.2f, "two players' legs moved the body south");
        }

        [Test]
        public void ADroppedPlayerResumesWithTheirTokenAndGetsTheirBriefingAgain()
        {
            var conns = new List<FakeConnection> { Create("A"), Join("B") };
            Say(conns[0], "{\"t\":\"addBot\"}");
            Say(conns[0], "{\"t\":\"addBot\"}");
            Say(conns[1], "{\"t\":\"ready\",\"on\":true}");
            Say(conns[0], "{\"t\":\"start\"}");
            Run(1);
            foreach (var c in conns) Say(c, "{\"t\":\"loaded\"}");
            RunUntil(() => _room.Match.Phase == MatchPhase.Gameplay);

            var b = conns[1];
            string token = b.Last("joined").GetProperty("token").GetString();
            int id = b.You;
            _server.OnDisconnected(b);
            Run(5);
            Assert.IsFalse(_room.Match.Players.Get(new PlayerId(id)).Connected);

            var b2 = new FakeConnection();
            Say(b2, "{\"t\":\"resume\",\"code\":\"" + _room.Code + "\",\"token\":\"" + token + "\"}");
            Run(2);
            Assert.AreEqual(id, b2.You);
            Assert.IsTrue(_room.Match.Players.Get(new PlayerId(id)).Connected);
            Assert.IsTrue(b2.Of("match").Any());
            Assert.IsTrue(b2.Of("ev").Any(e => e.GetProperty("k").GetString() == "brief"), "briefing replayed");
            Assert.IsTrue(b2.Of("s").Any());
        }

        [Test]
        public void SpectatorsCanWatchARunningMatchAndGetASeatAfterwards()
        {
            var host = Create("Host");
            for (int i = 0; i < 3; i++) Say(host, "{\"t\":\"addBot\"}");
            Say(host, "{\"t\":\"start\"}");
            Run(1);
            Say(host, "{\"t\":\"loaded\"}");
            RunUntil(() => _room.Match.Phase == MatchPhase.Gameplay);

            var watcher = Join("Late");
            Run(4);
            Assert.IsTrue(watcher.Last("joined").GetProperty("spectator").GetBoolean());
            var snap = watcher.Of("s").Last();
            Assert.AreEqual(0, snap.GetProperty("my").GetArrayLength());
            Assert.IsFalse(snap.TryGetProperty("sab", out _));
            Assert.IsFalse(watcher.Of("ev").Any(e => e.GetProperty("k").GetString() == "brief"), "watchers get no briefing");

            RunUntil(() => !_room.InMatch);
            Run(1);
            Assert.IsFalse(watcher.Last("joined").GetProperty("spectator").GetBoolean(), "seated for the next round");
            Assert.AreEqual(5, watcher.Last("lobby").GetProperty("seats").GetArrayLength());
        }

        [Test]
        public void HostLeavingTheLobbyHandsTheRoomToTheNextPerson()
        {
            var a = Create("A");
            var b = Join("B");
            Run(1);
            Assert.AreEqual(a.You, b.Last("lobby").GetProperty("host").GetInt32());
            _server.OnDisconnected(a);
            Run(2);
            Assert.AreEqual(b.You, b.Last("lobby").GetProperty("host").GetInt32());
            Run(50 * 16);
            Assert.AreEqual(1, b.Last("lobby").GetProperty("seats").GetArrayLength(), "the dropped seat is freed after the grace period");
        }

        [Test]
        public void OnlyTheHostCanStartAndEveryoneMustBeReady()
        {
            var a = Create("A");
            var b = Join("B");
            Say(a, "{\"t\":\"addBot\"}");
            Say(a, "{\"t\":\"addBot\"}");
            Say(b, "{\"t\":\"start\"}");
            Run(1);
            Assert.IsFalse(_room.InMatch, "non-host cannot start");
            Say(a, "{\"t\":\"start\"}");
            Run(1);
            Assert.IsFalse(_room.InMatch, "B is not ready");
            Assert.AreEqual("Everyone must be ready.", a.Last("err").GetProperty("text").GetString());
            Say(b, "{\"t\":\"ready\",\"on\":true}");
            Say(a, "{\"t\":\"start\"}");
            Run(1);
            Assert.IsTrue(_room.InMatch);
        }

        [Test]
        public void JoiningAFullRoomReplacesABot()
        {
            var a = Create("A");
            for (int i = 0; i < 5; i++) Say(a, "{\"t\":\"addBot\"}");
            Run(1);
            Assert.AreEqual(6, a.Last("lobby").GetProperty("seats").GetArrayLength());
            var b = Join("B");
            Run(1);
            var seats = b.Last("lobby").GetProperty("seats");
            Assert.AreEqual(6, seats.GetArrayLength());
            Assert.AreEqual(4, seats.EnumerateArray().Count(s => s.GetProperty("bot").GetBoolean()));
        }

        [Test]
        public void HostCanKeepBotsFromBeingTheSaboteur()
        {
            for (int round = 0; round < 6; round++)
            {
                _server = new GameServer(seed: 99 + round) { ForcedLength = MatchLength.Turbo };
                var host = Create("Solo");
                for (int i = 0; i < 3; i++) Say(host, "{\"t\":\"addBot\"}");
                Say(host, "{\"t\":\"settings\",\"botsSab\":false}");
                Say(host, "{\"t\":\"start\"}");
                Run(1);
                Say(host, "{\"t\":\"loaded\"}");
                RunUntil(() => _room.Match.Phase == MatchPhase.Warmup);
                Assert.AreEqual(host.You, _room.Match.Players.Saboteur.Id.Value);
            }
        }

        [Test]
        public void ChatIsRateLimitedAndCleaned()
        {
            var a = Create("A");
            var b = Join("B");
            for (int i = 0; i < 8; i++) Say(a, "{\"t\":\"chat\",\"text\":\"hi\\u0007 " + i + "\"}");
            Run(1);
            Assert.AreEqual(5, b.Of("chat").Count());
            Assert.AreEqual("hi 0", b.Of("chat").First().GetProperty("text").GetString());
        }

        [Test]
        public void GarbageMessagesAreIgnored()
        {
            var a = Create("A");
            foreach (var junk in new[] { "", "nope", "[]", "{\"t\":5}", "{\"t\":\"in\",\"c\":99,\"x\":\"NaN\"}", "{\"t\":\"vote\",\"p\":\"x\"}", new string('{', 5000) })
                Say(a, junk);
            Run(2);
            Assert.AreEqual(1, a.Last("lobby").GetProperty("seats").GetArrayLength());
        }
    }
}
