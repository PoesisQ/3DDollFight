using System;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    public enum LiveMove { Glancing, Jab, Hook, Uppercut, Heavy, PalmPush, Kick }

    [Serializable]
    public sealed class LiveCombatProfile
    {
        public string archetype, passive;
        public int hp = 100;
        public float stepMultiplier = 1.4f, parryBonus, counterBonus;
        public float heavyGuardMultiplier = 1, pushKickKnockMultiplier = 1, openRegenBonus;
        public float jabCostMultiplier = 1, lateComboMultiplier;
        public bool heavyArmor;
    }

    public readonly struct LiveMoveStats
    {
        public readonly int damage, cost, guardCost;
        public readonly float window, knock;
        public readonly string action;
        internal LiveMoveStats(string action, int damage, int cost, int guardCost, float window, float knock)
        {
            this.action = action; this.damage = damage; this.cost = cost; this.guardCost = guardCost;
            this.window = window; this.knock = knock;
        }
    }

    public static class LiveCombatMoves
    {
        static readonly LiveMoveStats[] Moves = {
            new LiveMoveStats("glancing", 2, 5, 4, .18f, .03f),
            new LiveMoveStats("jab", 7, 10, 14, .24f, .10f),
            new LiveMoveStats("hook", 11, 15, 22, .28f, .16f),
            new LiveMoveStats("uppercut", 12, 16, 24, .28f, .16f),
            new LiveMoveStats("heavy", 16, 22, 38, .30f, .32f),
            new LiveMoveStats("palm_push", 4, 20, 55, .26f, .45f),
            new LiveMoveStats("kick", 13, 20, 28, .32f, .38f)
        };
        public static LiveMoveStats Get(LiveMove move) => Moves[(int)move];
    }

    public sealed class LiveFighterState
    {
        public int hp { get; internal set; }
        public int maxHp { get; internal set; }
        public int combo { get; internal set; }
        public float stance { get; internal set; }
        public float meter { get; internal set; }
        public float staggerUntil { get; internal set; }
        public float burnoutUntil { get; internal set; }
        public float overdriveUntil { get; internal set; }
        public float buffUntil { get; internal set; }
        public float buffMultiplier { get; internal set; }
        internal float lastAttack, lastHit, lastParry, armorUntil, parryBuffUntil, dodgeBuffUntil;
        internal readonly LiveCombatProfile profile;

        internal LiveFighterState(LiveCombatProfile profile)
        {
            this.profile = profile ?? new LiveCombatProfile();
        }

        internal void Reset(bool party)
        {
            hp = maxHp = party || profile.hp <= 0 ? 100 : profile.hp;
            stance = 100; meter = 0; combo = 0;
            staggerUntil = burnoutUntil = overdriveUntil = armorUntil = 0;
            parryBuffUntil = dodgeBuffUntil = buffUntil = 0; buffMultiplier = 1;
            lastAttack = lastHit = lastParry = float.NegativeInfinity;
        }

        public bool Weakened(float now) => now < staggerUntil || now < burnoutUntil;

        internal void RefreshBuff(float now)
        {
            buffUntil = Mathf.Max(parryBuffUntil, dodgeBuffUntil);
            float bonus = Mathf.Clamp(profile.counterBonus, 0, .1f);
            buffMultiplier = now < parryBuffUntil ? 1.5f + bonus : now < dodgeBuffUntil ? 1.4f + bonus : 1;
        }

        internal void Advance(float from, float to, bool guarding, float regen)
        {
            RefreshBuff(to);
            if (to - lastHit > 1.2f) combo = 0;
            if (from < burnoutUntil)
            {
                if (to < burnoutUntil) return;
                stance = 50;
                from = burnoutUntil;
            }
            float start = Mathf.Max(from, Mathf.Max(lastAttack + .45f, staggerUntil));
            if (to <= start) return;
            float rate = guarding ? 4 : 14 + Mathf.Max(0, profile.openRegenBonus);
            stance = Mathf.Min(100, stance + (to - start) * rate * regen);
        }
    }

    public sealed class LiveCombatEvent
    {
        public DuelContact contact;
        public LiveMove move, sourceMove;
        public string zone;
        public int attackSide, guardSide, knockPlayer = -1;
        public float knockDistance;
        public bool interrupted, effectiveHit, knockout;
    }

    /// <summary>Local two-player simulation. Times are seconds on the active match clock.</summary>
    public sealed class LiveCombat
    {
        public const float TradeWindow = .015f;
        const float SweepStep = .025f;
        const float HistoryLimit = .20f;
        readonly bool overdriveEnabled;
        public LiveFighterState[] Fighters { get; }
        readonly List<LiveCombatEvent> events = new List<LiveCombatEvent>(8);
        public IReadOnlyList<LiveCombatEvent> Events => events;
        public bool HasPendingContacts => pending.Count != 0;

        struct Command
        {
            public int player, side;
            public LiveMove move;
            public bool knee, forceGlancing;
        }

        sealed class Strike
        {
            public Command command;
            public LiveMove move;
            public float end;
            public readonly LiveCombatFrame targetStart = new LiveCombatFrame();
            public bool avoided;
            public Vector3 dodgePoint;
            public bool BothHands => command.move == LiveMove.PalmPush;
            public bool Leg => command.move == LiveMove.Kick;
            public int LimbMask => Leg ? 4 << command.side : BothHands ? 3 : 1 << command.side;
        }

        enum Result { Hit, Block, Parry, Dodge }
        struct Contact
        {
            public Strike strike;
            public LiveMove move;
            public Result result;
            public int guardSide, round;
            public string zone;
            public Vector3 point;
            public float time, stateMultiplier;
            public bool overdrive, intercept, buffed, armored, heavyPunish, suddenDeath;
        }

        readonly List<Command> commands = new List<Command>(4);
        readonly List<Strike> strikes = new List<Strike>(8);
        readonly List<Contact> pending = new List<Contact>(8);
        readonly LiveCombatFrame[] previous = { new LiveCombatFrame(), new LiveCombatFrame() };
        readonly LiveCombatFrame[] sampled = { new LiveCombatFrame(), new LiveCombatFrame() };
        readonly LiveCombatFrame[] current = new LiveCombatFrame[2];
        readonly LiveCombatFrame[,] windupTargets = new LiveCombatFrame[2, 4];
        readonly float[,] windupStarts = new float[2, 4];
        readonly int[] winding = new int[2];
        readonly int[] touching = new int[2];
        readonly bool[,] kneeContact = new bool[2, 2];
        bool hasPose, suddenDeath;
        float lastPoseTime, stateTime, regenMultiplier;
        int round, eventSequence;

        public LiveCombat(LiveCombatProfile p0, LiveCombatProfile p1, bool overdriveEnabled = false)
        {
            Fighters = new[] { new LiveFighterState(p0), new LiveFighterState(p1) };
            this.overdriveEnabled = overdriveEnabled;
            for (int p = 0; p < 2; p++)
                for (int limb = 0; limb < 4; limb++) windupTargets[p, limb] = new LiveCombatFrame();
            ResetRound();
        }

        public void ResetRound(float now = 0, bool party = false)
        {
            ResetTracking();
            pending.Clear(); events.Clear();
            foreach (var fighter in Fighters) fighter.Reset(party);
            stateTime = lastPoseTime = now;
        }

        /// <summary>Discard motion history across a tracking gap. Real contacts already found can still settle.</summary>
        public void ResetTracking()
        {
            hasPose = false; commands.Clear(); strikes.Clear();
            touching[0] = touching[1] = 0;
            winding[0] = winding[1] = 0;
        }

        public bool IsStriking(int player)
        {
            foreach (var strike in strikes)
                if (strike.command.player == player && strike.move != LiveMove.Glancing) return true;
            return false;
        }

        /// <summary>Queue one newly recognized outward stroke. Repeated pose samples are not new commands.</summary>
        public void Submit(int player, LiveMove move, int side, bool knee = false, bool forceGlancing = false)
        {
            if ((uint)player > 1 || (uint)side > 1 || (uint)move > (uint)LiveMove.Kick)
                throw new ArgumentOutOfRangeException(nameof(move), "Invalid live strike, player or side.");
            commands.Add(new Command { player = player, side = side, move = move, knee = knee, forceGlancing = forceGlancing });
        }

        public void Step(float now, LiveCombatFrame p0, LiveCombatFrame p1, bool legsEnabled = true,
            float regenMultiplier = 1, int round = 1, bool suddenDeath = false)
        {
            if (p0 == null || p1 == null) throw new ArgumentNullException(nameof(p0));
            if (!float.IsFinite(now) || now < stateTime || (hasPose && now < lastPoseTime))
                throw new ArgumentOutOfRangeException(nameof(now), "Real-time combat requires a monotonic match clock.");
            events.Clear();
            if (Fighters[0].hp == 0 || Fighters[1].hp == 0) { commands.Clear(); return; }
            current[0] = p0; current[1] = p1;
            this.regenMultiplier = regenMultiplier; this.round = round; this.suddenDeath = suddenDeath;
            float start = hasPose ? lastPoseTime : now;
            if (!hasPose)
            {
                previous[0].CopyPose(p0); previous[1].CopyPose(p1);
            }
            else if (now - start > HistoryLimit)
            {
                // Finish existing windows, including verified dodges, at their original
                // times. A newly recognized gesture cannot be backdated over a long frame.
                Sweep(start, now, legsEnabled);
                previous[0].CopyPose(p0); previous[1].CopyPose(p1);
                start = now;
            }
            SettleThrough(start);
            if (Fighters[0].hp > 0 && Fighters[1].hp > 0)
            {
                for (int player = 0; player < 2; player++)
                {
                    if (current[player].overdriveGesture) ActivateOverdrive(player, start);
                    int mask = current[player].windupMask & (legsEnabled ? 15 : 3);
                    for (int limb = 0; limb < 4; limb++)
                    {
                        int bit = 1 << limb;
                        if ((mask & bit) == 0 || (winding[player] & bit) != 0) continue;
                        windupTargets[player, limb].CopyPose(previous[1 - player]);
                        windupStarts[player, limb] = start;
                    }
                    winding[player] |= mask;
                }
                foreach (var command in commands)
                    if (command.move != LiveMove.Kick || legsEnabled) StartStrike(command, start);
                // The release sample turns its windup bit off; let its command claim the
                // saved target before dropping a cancelled or completed preparation.
                for (int p = 0; p < 2; p++) winding[p] &= current[p].windupMask & (legsEnabled ? 15 : 3);
                Sweep(start, now, legsEnabled);
            }
            commands.Clear();
            previous[0].CopyPose(p0); previous[1].CopyPose(p1);
            lastPoseTime = now; hasPose = true;
        }

        void StartStrike(Command command, float start)
        {
            var fighter = Fighters[command.player];
            var move = command.forceGlancing || fighter.Weakened(start) ? LiveMove.Glancing : command.move;
            var spec = LiveCombatMoves.Get(move);
            float cost = spec.cost * (move == LiveMove.Jab ? Positive(fighter.profile.jabCostMultiplier) : 1);
            fighter.lastAttack = start;
            if (start >= fighter.burnoutUntil)
            {
                fighter.stance = Mathf.Max(0, fighter.stance - cost);
                if (fighter.stance == 0) { Burnout(command.player, start); move = LiveMove.Glancing; }
            }
            var strike = new Strike { command = command, move = move, end = start + LiveCombatMoves.Get(move).window };
            int windups = strike.LimbMask & winding[command.player];
            int first = -1;
            for (int limb = 0; limb < 4; limb++)
                if ((windups & (1 << limb)) != 0 &&
                    (first < 0 || windupStarts[command.player, limb] < windupStarts[command.player, first])) first = limb;
            strike.targetStart.CopyPose(first < 0 ? previous[1 - command.player] : windupTargets[command.player, first]);
            // Two arms can have independent windows. A genuinely new motion of the same
            // limb replaces its old window, including a fresh unchambered glancing stroke.
            for (int i = strikes.Count - 1; i >= 0; i--)
                if (strikes[i].command.player == command.player && (strikes[i].LimbMask & strike.LimbMask) != 0)
                    strikes.RemoveAt(i);
            if (move == LiveMove.Heavy && fighter.profile.heavyArmor) fighter.armorUntil = strike.end;
            strikes.Add(strike);
        }

        void ActivateOverdrive(int player, float time)
        {
            var f = Fighters[player];
            if (!overdriveEnabled || f.meter < 100 || time < f.overdriveUntil) return;
            f.meter = 0; f.overdriveUntil = time + 5; f.stance = Mathf.Min(100, f.stance + 50);
        }

        void Sweep(float start, float end, bool legs)
        {
            if (strikes.Count == 0 && (touching[0] | touching[1]) == 0) { SettleThrough(end); return; }
            float span = end - start;
            float travel = LiveCombatGeometry.MaxTravel(previous[0], current[0]) +
                LiveCombatGeometry.MaxTravel(previous[1], current[1]);
            int steps = Mathf.Max(1, Mathf.Max(Mathf.CeilToInt(travel / SweepStep), Mathf.CeilToInt(span / TradeWindow)));
            float time = start;
            if (!SampleAt(time, start, span, legs) || span <= 0) return;
            for (int i = 1; i <= steps; i++)
            {
                float grid = i == steps ? end : Mathf.LerpUnclamped(start, end, i / (float)steps);
                // Include exact window endpoints between spatial samples.
                float next;
                do
                {
                    next = grid;
                    foreach (var strike in strikes)
                        if (strike.end > time && strike.end < next) next = strike.end;
                    if (!SampleAt(next, start, span, legs)) return;
                    time = next;
                } while (next < grid);
            }
        }

        bool SampleAt(float time, float start, float span, bool legs)
        {
            SettleThrough(time);
            if (Fighters[0].hp == 0 || Fighters[1].hp == 0) return false;
            float t = span > 0 ? Mathf.Clamp01((time - start) / span) : 1;
            for (int p = 0; p < 2; p++) sampled[p].Interpolate(previous[p], current[p], t);
            for (int p = 0; p < 2; p++)
                if (touching[p] != 0) ReleaseSeparatedLimbs(p, time, legs);
            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                var strike = strikes[i];
                if ((!legs && strike.Leg) || time > strike.end || Evaluate(strike, time, legs))
                    strikes.RemoveAt(i);
                else if (time >= strike.end)
                {
                    if (strike.avoided && strike.move != LiveMove.Glancing)
                        Queue(strike, Result.Dodge, time, strike.dodgePoint, "", -1);
                    strikes.RemoveAt(i);
                }
            }
            return true;
        }

        void ReleaseSeparatedLimbs(int p, float time, bool legs)
        {
            var source = sampled[p]; var target = sampled[1 - p]; var defense = current[1 - p];
            int guard = Fighters[1 - p].Weakened(time) ? 0 : defense.guardMask | defense.parryMask;
            for (int limb = 0; limb < 4; limb++)
            {
                int mask = 1 << limb;
                if ((touching[p] & mask) == 0) continue;
                int side = limb % 2;
                bool kick = limb >= 2, knee = kick && kneeContact[p, side];
                if (guard != 0 && LiveCombatGeometry.GuardContact(source, side, false, kick, knee, target, guard, out _, out _)) continue;
                if (!LiveCombatGeometry.HurtContact(source, side, false, kick, knee, target, legs, out _, out _, out _))
                    touching[p] &= ~mask;
            }
        }

        bool Evaluate(Strike strike, float time, bool legs)
        {
            int player = strike.command.player, other = 1 - player, side = strike.command.side;
            bool both = strike.BothHands;
            if (strike.move == LiveMove.Glancing)
            {
                int available = strike.LimbMask & ~touching[player];
                if (available == 0) return false;
                if (both && available != 3) { both = false; side = available == 1 ? 0 : 1; }
            }
            var source = sampled[player]; var target = sampled[other]; var input = current[other];
            Vector3 point;
            if (!Fighters[other].Weakened(time))
            {
                if (input.parryMask != 0 && time - Fighters[other].lastParry >= .55f &&
                    LiveCombatGeometry.GuardContact(source, side, both, strike.Leg, strike.command.knee,
                        target, input.parryMask, out int parrySide, out point))
                { Queue(strike, Result.Parry, time, point, "guard", parrySide); return true; }
                int guarding = input.guardMask | input.parryMask;
                if (guarding != 0 && LiveCombatGeometry.GuardContact(source, side, both, strike.Leg,
                    strike.command.knee, target, guarding, out int guardSide, out point))
                { Queue(strike, Result.Block, time, point, "guard", guardSide); return true; }
            }
            if (LiveCombatGeometry.HurtContact(source, side, both, strike.Leg, strike.command.knee,
                target, legs, out _, out var zone, out point))
            { Queue(strike, Result.Hit, time, point, zone, -1); return true; }
            if (!strike.avoided && input.dodging && LiveCombatGeometry.HurtContact(source, side, both,
                strike.Leg, strike.command.knee, strike.targetStart, legs, out int hurt, out _, out _) &&
                LiveCombatGeometry.HurtVisible(target, hurt))
            {
                strike.avoided = true; strike.dodgePoint = target.bones[2];
            }
            return false;
        }

        void Queue(Strike strike, Result result, float time, Vector3 position, string zone, int guardSide)
        {
            int player = strike.command.player, other = 1 - player;
            var attacker = Fighters[player]; var defender = Fighters[other];
            if (result != Result.Dodge)
            {
                touching[player] |= strike.LimbMask;
                if (strike.Leg) kneeContact[player, strike.command.side] = strike.command.knee;
            }
            bool intercept = strike.move == LiveMove.Jab && current[other].windingUp;
            float punish = intercept || defender.Weakened(time) || (strike.move == LiveMove.Uppercut && current[other].crouching) ? 1.25f : 1;
            attacker.RefreshBuff(time);
            pending.Add(new Contact { strike = strike, move = strike.move, result = result, guardSide = guardSide,
                point = position, zone = zone, time = time, round = round, overdrive = time < attacker.overdriveUntil,
                intercept = intercept, buffed = attacker.buffMultiplier > 1, armored = time < defender.armorUntil,
                heavyPunish = strike.move == LiveMove.Heavy && defender.Weakened(time),
                stateMultiplier = Mathf.Max(punish, attacker.buffMultiplier), suddenDeath = suddenDeath });
        }

        void AdvanceState(float time)
        {
            if (time <= stateTime) return;
            for (int p = 0; p < 2; p++)
                Fighters[p].Advance(stateTime, time, (current[p].guardMask | current[p].parryMask) != 0, regenMultiplier);
            stateTime = time;
        }

        void SettleThrough(float time)
        {
            while (pending.Count > 0 && time - pending[0].time >= TradeWindow) ResolveTrade();
            AdvanceState(pending.Count == 0 ? time : pending[0].time);
        }

        /// <summary>At the round deadline, publish already detected contacts without opening any more attack time.</summary>
        public void FlushContacts()
        {
            while (pending.Count > 0) ResolveTrade();
        }

        void ResolveTrade()
        {
            // The first contact establishes a fixed (non-transitive) 15 ms group. Contacts
            // already contain both players' pre-impact states, including across render frames.
            // HP and stagger are published together after collecting either direction.
            float first = pending[0].time;
            int count = 0, landedMask = 0;
            while (count < pending.Count && pending[count].time - first < TradeWindow)
            {
                var hit = pending[count++];
                AdvanceState(hit.time);
                var feedback = Resolve(hit);
                if (feedback.effectiveHit) landedMask |= 1 << feedback.contact.attacker;
                events.Add(feedback);
            }
            if (landedMask == 1 || landedMask == 2) Fighters[landedMask == 1 ? 1 : 0].combo = 0;
            pending.RemoveRange(0, count);
            if (Fighters[0].hp == 0 || Fighters[1].hp == 0) { pending.Clear(); strikes.Clear(); }
        }

        LiveCombatEvent Resolve(Contact hit)
        {
            int p = hit.strike.command.player, other = 1 - p;
            var attacker = Fighters[p]; var target = Fighters[other];
            LiveMove move = hit.move; var stats = LiveCombatMoves.Get(move);
            var e = new LiveCombatEvent { move = move, sourceMove = hit.strike.command.move, zone = hit.zone,
                attackSide = hit.strike.command.side, guardSide = hit.guardSide };
            float time = hit.time;
            var contact = e.contact = new DuelContact { id = "live-" + (++eventSequence), action = stats.action,
                attacker = p, defender = other, time = time, round = hit.round, position = HumanoidReplay.StageToUnity(hit.point) };
            if (hit.result == Result.Parry && time - target.lastParry >= .55f)
            {
                contact.outcome = "parry"; contact.label = "精准拨挡 · 反击强化";
                target.lastParry = time; target.stance = Mathf.Min(100, target.stance + 25);
                target.parryBuffUntil = time + 1.5f; target.RefreshBuff(time);
                Stagger(p, time, .65f); AddMeter(other, 22);
                e.knockPlayer = p; e.knockDistance = .25f;
                attacker.combo = 0; return e;
            }
            if (hit.result == Result.Dodge)
            {
                contact.outcome = "perfect_dodge"; contact.label = "完美闪避 · 反击强化";
                target.stance = Mathf.Min(100, target.stance + 20);
                target.dodgeBuffUntil = time + 1.2f; target.RefreshBuff(time);
                AddMeter(other, 18); attacker.combo = 0; return e;
            }
            bool blocked = hit.result == Result.Block || hit.result == Result.Parry;
            float guardCost = stats.guardCost * (move == LiveMove.Heavy ? Positive(attacker.profile.heavyGuardMultiplier) : 1);
            bool broken = blocked && target.stance < guardCost;
            if (blocked) target.stance = Mathf.Max(0, target.stance - guardCost);
            e.knockPlayer = other;
            float knock = stats.knock;
            if (move == LiveMove.PalmPush || move == LiveMove.Kick) knock *= Positive(attacker.profile.pushKickKnockMultiplier);
            if (blocked && !broken)
            {
                contact.outcome = "block"; contact.label = "护架格挡";
                contact.damage = move == LiveMove.Heavy || (hit.overdrive && move != LiveMove.Glancing) ? 2 : 0;
                e.knockDistance = move == LiveMove.PalmPush ? knock : Mathf.Min(.08f, knock);
                attacker.combo = 0;
            }
            else
            {
                if (broken) { Burnout(other, time); Stagger(other, time, .8f); }
                e.effectiveHit = move != LiveMove.Glancing;
                contact.heavyPunish = hit.heavyPunish;
                contact.outcome = broken ? "guard_break" : e.effectiveHit ? "hit" : "glancing";
                contact.label = broken ? "破防" : !e.effectiveHit ? "虚招 −2" : hit.buffed ? "强化反击" :
                    hit.intercept ? "截击" : "命中";
                if (e.effectiveHit)
                {
                    attacker.combo = time - attacker.lastHit <= 1.2f ? attacker.combo + 1 : 1;
                    attacker.lastHit = time;
                    contact.comboCount = attacker.combo;
                    contact.counter = hit.buffed || hit.intercept;
                    float combo = attacker.combo <= 2 ? 1 : attacker.combo == 3 ? .85f : .70f;
                    if (attacker.combo >= 3) combo = Mathf.Max(combo, Mathf.Clamp01(attacker.profile.lateComboMultiplier));
                    float zone = hit.zone == "head" ? 1.25f : hit.zone == "leg" ? .8f : 1;
                    contact.damage = Mathf.RoundToInt(stats.damage * zone * hit.stateMultiplier * combo * (hit.overdrive ? 1.2f : 1));
                    if (hit.zone == "head") contact.label += " · 头部";
                    else if (hit.zone == "leg") contact.label += " · 腿部";
                    if (!broken && !(hit.armored && move == LiveMove.Jab))
                    {
                        Stagger(other, time, move == LiveMove.Jab ? .28f : .42f);
                        e.interrupted = hit.intercept;
                    }
                    AddMeter(p, 10); AddMeter(other, 12);
                }
                else contact.damage = stats.damage;
                e.knockDistance = knock * (contact.comboCount >= 3 ? 1.6f : 1);
            }
            int hpBefore = target.hp;
            int minimum = hit.suddenDeath && !e.effectiveHit ? Mathf.Min(hpBefore, 1) : 0;
            target.hp = Mathf.Max(minimum, hpBefore - (int)contact.damage);
            if (hit.suddenDeath)
            {
                contact.damage = hpBefore - target.hp;
                if (contact.outcome == "glancing") contact.label = contact.damage > 0 ? "虚招 −" + (int)contact.damage : "虚招";
            }
            e.knockout = hpBefore > 0 && target.hp == 0;
            return e;
        }

        static float Positive(float multiplier) => multiplier > 0 ? multiplier : 1;

        void AddMeter(int player, float amount)
        {
            if (overdriveEnabled) Fighters[player].meter = Mathf.Min(100, Fighters[player].meter + amount);
        }

        void Burnout(int player, float time)
        {
            var f = Fighters[player];
            if (time < f.burnoutUntil) return;
            f.stance = 0; f.burnoutUntil = time + 2;
            WeakenStrikes(player, time);
        }

        void Stagger(int player, float time, float duration)
        {
            Fighters[player].staggerUntil = Mathf.Max(Fighters[player].staggerUntil, time + duration);
            WeakenStrikes(player, time);
        }

        void WeakenStrikes(int player, float time)
        {
            Fighters[player].armorUntil = 0;
            foreach (var strike in strikes)
                if (strike.command.player == player)
                {
                    strike.move = LiveMove.Glancing;
                    strike.end = Mathf.Min(strike.end, time + LiveCombatMoves.Get(LiveMove.Glancing).window);
                }
        }

        /// <summary>Build the existing B-key debug overlay from the exact rule geometry, only while it is visible.</summary>
        public void WriteGeometry(DuelFrame frame, LiveCombatFrame p0, LiveCombatFrame p1, bool legsEnabled)
        {
            var hurt = new List<DuelCapsule>(20); var attack = new List<DuelCapsule>(6);
            for (int p = 0; p < 2; p++)
            {
                var pose = p == 0 ? p0 : p1;
                int mask = Fighters[p].Weakened(lastPoseTime) ? 0 : pose.guardMask | pose.parryMask;
                LiveCombatGeometry.AddDefense(hurt, p, pose, legsEnabled, mask);
            }
            foreach (var strike in strikes)
            {
                int p = strike.command.player;
                for (int hand = 0; hand < (strike.BothHands ? 2 : 1); hand++)
                    LiveCombatGeometry.AddWeapon(attack, p, p == 0 ? p0 : p1, strike.Leg,
                        strike.BothHands ? hand : strike.command.side, strike.command.knee);
            }
            frame.hurtCapsules = hurt.ToArray(); frame.attackCapsules = attack.ToArray();
        }
    }
}
