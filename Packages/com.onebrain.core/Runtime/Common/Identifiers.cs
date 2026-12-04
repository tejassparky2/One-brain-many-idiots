using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    /// <summary>Server-side identity of a connected human. Assigned by the transport layer after authentication; never taken from client payloads.</summary>
    public readonly struct PlayerId : IEquatable<PlayerId>, IComparable<PlayerId>
    {
        public readonly int Value;
        public PlayerId(int value) { Value = value; }

        public static readonly PlayerId None = new PlayerId(-1);
        public bool IsValid => Value >= 0;

        public bool Equals(PlayerId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is PlayerId other && Equals(other);
        public override int GetHashCode() => Value;
        public int CompareTo(PlayerId other) => Value.CompareTo(other.Value);
        public static bool operator ==(PlayerId a, PlayerId b) => a.Value == b.Value;
        public static bool operator !=(PlayerId a, PlayerId b) => a.Value != b.Value;
        public override string ToString() => IsValid ? "P" + Value : "None";
    }

    /// <summary>The six logical control channels of the shared body.</summary>
    public enum BodyChannel
    {
        LeftArm = 0,
        RightArm = 1,
        LeftLeg = 2,
        RightLeg = 3,
        Head = 4,
        Torso = 5,
    }

    public static class BodyChannels
    {
        public const int Count = 6;

        public static readonly IReadOnlyList<BodyChannel> All = new[]
        {
            BodyChannel.LeftArm, BodyChannel.RightArm, BodyChannel.LeftLeg,
            BodyChannel.RightLeg, BodyChannel.Head, BodyChannel.Torso,
        };

        public static readonly IReadOnlyList<BodyChannel> Limbs = new[]
        {
            BodyChannel.LeftArm, BodyChannel.RightArm, BodyChannel.LeftLeg, BodyChannel.RightLeg,
        };

        public static bool IsArm(BodyChannel c) => c == BodyChannel.LeftArm || c == BodyChannel.RightArm;
        public static bool IsLeg(BodyChannel c) => c == BodyChannel.LeftLeg || c == BodyChannel.RightLeg;

        public static string DisplayName(BodyChannel c)
        {
            switch (c)
            {
                case BodyChannel.LeftArm: return "Left Arm";
                case BodyChannel.RightArm: return "Right Arm";
                case BodyChannel.LeftLeg: return "Left Leg";
                case BodyChannel.RightLeg: return "Right Leg";
                case BodyChannel.Head: return "Head";
                case BodyChannel.Torso: return "Torso";
                default: return c.ToString();
            }
        }
    }

    public enum Role
    {
        Crew = 0,
        Saboteur = 1,
    }

    public enum Team
    {
        None = 0,
        Crew = 1,
        Saboteur = 2,
    }

    /// <summary>Formats authoritative tick counts as mm:ss for incident boards and logs.</summary>
    public static class TimeFormat
    {
        public static string Clock(int ticks, int tickRate)
        {
            int totalSeconds = ticks / Math.Max(1, tickRate);
            return (totalSeconds / 60).ToString("00") + ":" + (totalSeconds % 60).ToString("00");
        }
    }
}
