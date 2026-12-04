using System;
using System.Collections.Generic;

namespace OneBrain.Core
{
    public enum HijackRequestResult
    {
        Started = 0,
        NotSaboteur,
        WrongPhase,
        AbilitiesDisabled,
        InitialProtection,
        OnCooldown,
        NoCharges,
        AlreadyActive,
        TargetIsOwnChannel,
        TargetNotHumanControlled,
        TargetProtected,
    }

    public enum HijackEndReason
    {
        Expired = 0,
        MeetingStarted,
        SaboteurRemoved,
        SaboteurDisconnected,
        VictimUnavailable,
        MatchEnded,
    }

    [Serializable]
    public sealed class HijackRecord
    {
        public PlayerId Saboteur;
        public PlayerId Victim;
        public BodyChannel Channel;
        public int StartActiveTick;
        public int EndActiveTick = -1;
        public HijackEndReason EndReason;
        public bool LeftTrace;

        public override string ToString() => Saboteur + " hijacked " + Victim + "'s " + BodyChannels.DisplayName(Channel) + " @" + StartActiveTick + "-" + EndActiveTick + " (" + EndReason + (LeftTrace ? ", traced" : "") + ")";
    }

    /// <summary>
    /// Charges, cooldowns, protections and lifetime of Body Hijacks. All timers run on the
    /// active mission clock, so meetings neither advance cooldowns nor regenerate charges.
    /// </summary>
    public sealed class HijackService
    {
        private readonly BalanceConfig _config;
        private readonly PlayerRegistry _players;
        private readonly BodyInputRouter _router;
        private readonly Action<GameEvent> _emit;

        private readonly Dictionary<PlayerId, int> _victimProtectedUntil = new Dictionary<PlayerId, int>();
        private readonly List<HijackRecord> _history = new List<HijackRecord>();
        private int _regenProgressTicks;
        private int _cooldownUntilActiveTick;
        private HijackRecord _active;

        public int Charges { get; private set; }
        public int BonusChargesGranted { get; private set; }
        public bool Enabled { get; private set; }
        /// <summary>Suspended while the Saboteur is disconnected (grace period). Not a permanent disable.</summary>
        public bool Suspended { get; set; }
        public HijackRecord Active => _active;
        public IReadOnlyList<HijackRecord> History => _history;

        /// <summary>Raised (server-side) after a hijack starts; evidence service subscribes.</summary>
        public event Action<HijackRecord> HijackStarted;

        public HijackService(BalanceConfig config, PlayerRegistry players, BodyInputRouter router, Action<GameEvent> emit)
        {
            _config = config;
            _players = players;
            _router = router;
            _emit = emit;
            Charges = config.StartingHijackCharges;
            Enabled = true;
        }

        public int CooldownRemainingTicks(int activeTick) => Math.Max(0, _cooldownUntilActiveTick - activeTick);

        /// <summary>Validate and start a hijack. Never trust the client's claim of being the Saboteur.</summary>
        public HijackRequestResult TryStart(PlayerId requester, BodyChannel target, int activeTick, bool gameplayPhase)
        {
            if (!_players.TryGet(requester, out var sab) || sab.Role != Role.Saboteur) return HijackRequestResult.NotSaboteur;
            if (!gameplayPhase) return HijackRequestResult.WrongPhase;
            if (!Enabled || Suspended || !sab.IsActive) return HijackRequestResult.AbilitiesDisabled;
            if (activeTick < _config.ToTicks(_config.InitialProtectionSeconds)) return HijackRequestResult.InitialProtection;
            if (_active != null) return HijackRequestResult.AlreadyActive;
            if (activeTick < _cooldownUntilActiveTick) return HijackRequestResult.OnCooldown;
            if (Charges <= 0) return HijackRequestResult.NoCharges;

            var eff = _router.GetEffective(target);
            if (eff.Controller == requester) return HijackRequestResult.TargetIsOwnChannel;
            if (sab.AssignedChannels.Contains(target)) return HijackRequestResult.TargetIsOwnChannel;
            if ((eff.Source != ControlSource.Owner && eff.Source != ControlSource.Pilot) || !eff.Controller.IsValid)
                return HijackRequestResult.TargetNotHumanControlled;
            if (_victimProtectedUntil.TryGetValue(eff.Controller, out int until) && activeTick < until)
                return HijackRequestResult.TargetProtected;

            Charges--;
            _active = new HijackRecord { Saboteur = requester, Victim = eff.Controller, Channel = target, StartActiveTick = activeTick };
            _history.Add(_active);
            _router.BeginHijack(target, requester);

            _emit(new HijackStatusEvent
            {
                Audience = Audience.To(requester), Active = true, Target = target, RemainingCharges = Charges,
                ActiveUntilTick = activeTick + _config.ToTicks(_config.HijackDurationSeconds),
            });
            _emit(new ControlOverriddenEvent { Audience = Audience.To(_active.Victim), Channel = target, Overridden = true });
            HijackStarted?.Invoke(_active);
            return HijackRequestResult.Started;
        }

        /// <summary>Advance one active-gameplay tick (call only while the mission clock runs).</summary>
        public void Tick(int activeTick)
        {
            if (_active != null)
            {
                if (activeTick - _active.StartActiveTick >= _config.ToTicks(_config.HijackDurationSeconds)) End(HijackEndReason.Expired, activeTick);
                else if (!_players.Get(_active.Victim).IsActive) End(HijackEndReason.VictimUnavailable, activeTick);
            }

            if (Enabled && Charges < _config.MaxHijackCharges)
            {
                _regenProgressTicks++;
                if (_regenProgressTicks >= _config.ToTicks(_config.ChargeRegenSeconds))
                {
                    _regenProgressTicks = 0;
                    Charges++;
                }
            }
            else _regenProgressTicks = 0;
        }

        public void Cancel(HijackEndReason reason, int activeTick)
        {
            if (_active != null) End(reason, activeTick);
        }

        private void End(HijackEndReason reason, int activeTick)
        {
            var rec = _active;
            _active = null;
            rec.EndActiveTick = activeTick;
            rec.EndReason = reason;
            _router.EndHijack(rec.Channel);
            _cooldownUntilActiveTick = activeTick + _config.ToTicks(_config.HijackCooldownSeconds);
            _victimProtectedUntil[rec.Victim] = activeTick + _config.ToTicks(_config.TargetProtectionSeconds);

            _emit(new HijackStatusEvent { Audience = Audience.To(rec.Saboteur), Active = false, Target = rec.Channel, RemainingCharges = Charges, Note = reason.ToString() });
            _emit(new ControlOverriddenEvent { Audience = Audience.To(rec.Victim), Channel = rec.Channel, Overridden = false });
            _emit(new HijackRecordEvent { Audience = Audience.ServerOnly, Record = rec });
        }

        /// <summary>Permanently disables hijacking (Saboteur removed or departed).</summary>
        public void Disable(HijackEndReason reason, int activeTick)
        {
            Cancel(reason, activeTick);
            Enabled = false;
            Charges = 0;
        }

        /// <summary>Grants a verified-mission bonus charge, respecting capacity and per-match limit.</summary>
        public bool TryGrantBonusCharge()
        {
            if (!Enabled || BonusChargesGranted >= _config.MaxBonusChargesPerMatch || Charges >= _config.MaxHijackCharges) return false;
            BonusChargesGranted++;
            Charges++;
            return true;
        }
    }
}
