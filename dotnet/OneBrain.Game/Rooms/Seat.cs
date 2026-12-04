using OneBrain.Core;

namespace OneBrain.Game.Rooms
{
    /// <summary>A transport connection (WebSocket in production, fake in tests). Send must be thread-safe.</summary>
    public interface IClientConnection
    {
        int ConnectionId { get; }
        void Send(string json);
        void Close();
    }

    public sealed class Seat
    {
        public readonly PlayerId Id;
        public string Name;
        public readonly bool IsBot;
        /// <summary>Secret used to resume this seat after a dropped connection.</summary>
        public readonly string Token;
        public IClientConnection Connection;
        public bool Ready;
        public bool Loaded;
        public int Color;
        /// <summary>Room tick at which the connection dropped (lobby seats are freed after a grace period).</summary>
        public int DisconnectedAtTick = -1;
        public int ChatTokens = 5;
        public int PingTokens = 3;
        public int Bookmarks;
        public uint Sequence;

        public Seat(PlayerId id, string name, bool isBot, string token)
        {
            Id = id;
            Name = name;
            IsBot = isBot;
            Token = token;
        }

        public bool Connected => IsBot || Connection != null;
    }

    public enum MatchLength { Standard = 0, Quick = 1, Turbo = 2 }

    public static class Presets
    {
        /// <summary>Balance values. Standard = the design brief's initial values.</summary>
        public static BalanceConfig For(MatchLength length)
        {
            var c = new BalanceConfig();
            switch (length)
            {
                case MatchLength.Quick:
                    c.MissionDurationSeconds = 240f;
                    c.MeetingTimesSeconds = new[] { 90f, 170f };
                    c.DiscussionSeconds = 25f;
                    c.VotingSeconds = 12f;
                    c.HijackCooldownSeconds = 30f;
                    c.ChargeRegenSeconds = 60f;
                    break;
                case MatchLength.Turbo: // automated tests and demos only
                    c.LoadingTimeoutSeconds = 10f;
                    c.RoleRevealSeconds = 1f;
                    c.WarmupSeconds = 1f;
                    c.MissionDurationSeconds = 60f;
                    c.MeetingTimesSeconds = new[] { 25f };
                    c.DiscussionSeconds = 5f;
                    c.VotingSeconds = 8f;
                    c.ResolutionSeconds = 1f;
                    c.InitialProtectionSeconds = 2f;
                    c.HijackCooldownSeconds = 4f;
                    c.ChargeRegenSeconds = 8f;
                    break;
            }
            return c;
        }
    }
}
