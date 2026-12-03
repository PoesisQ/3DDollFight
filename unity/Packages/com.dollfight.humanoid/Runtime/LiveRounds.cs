using UnityEngine;

namespace DollFight
{
    /// <summary>Round clock in real seconds. Both fighters' results enter together.</summary>
    public sealed class LiveRounds
    {
        public readonly DuelFrame Frame = new DuelFrame {
            health = new float[2], maxHealth = new float[2], guardEnergy = new float[2],
            power = new int[2], ultimateUsed = new bool[2], comboCooldown = new float[2],
            ultimateCooldown = new float[2], burnout = new bool[2], wins = new int[2]
        };
        public bool Party { get; private set; }
        public float Regulation => 55f;
        public bool Fighting => Frame.roundState == "fighting";
        public bool Finished => Frame.matchState == "finished";
        public float Elapsed { get; private set; }
        bool recentered;

        public void Restart(bool party)
        {
            Party = party;
            Elapsed = 0;
            Frame.round = 1;
            Frame.wins[0] = Frame.wins[1] = 0;
            Frame.matchState = "active";
            Frame.matchWinner = Frame.roundWinner = -1;
            Frame.roundState = "waiting";
            Frame.roundRemaining = 3f;
            Frame.time = 0;
            Frame.matchLabel = Frame.roundLabel = Frame.roundReason = Frame.lastContact = "";
            Frame.overtime = false;
            recentered = false;
        }

        public void StartCountdown()
        {
            if (Frame.roundState == "finished" && Frame.roundWinner >= 0) Frame.round++;
            Frame.roundState = "ready";
            Frame.roundRemaining = 3f;
            Frame.roundWinner = -1;
            Frame.roundLabel = Frame.roundReason = Frame.lastContact = "";
            Frame.overtime = false;
            recentered = false;
        }

        // The controller samples the horizontal origins once, in the last second.
        public bool AdvanceCountdown(float dt)
        {
            Frame.roundRemaining = Mathf.Max(0, Frame.roundRemaining - dt);
            bool recenter = !recentered && Frame.roundRemaining <= 1f;
            recentered |= recenter;
            if (Frame.roundRemaining <= 0)
            {
                Frame.roundState = "fighting";
                Frame.roundRemaining = Regulation;
            }
            return recenter;
        }

        public bool AdvanceResult(float dt)
        {
            Frame.roundRemaining = Mathf.Max(0, Frame.roundRemaining - dt);
            return Frame.roundRemaining <= 0;
        }

        // The final sweep is clipped at the buzzer. Party overtime has no time limit.
        public float FightStep(float dt) => Party && Frame.overtime ? dt : Mathf.Min(dt, Frame.roundRemaining);

        public void AdvanceFight(float dt, bool firstScored, bool secondScored, bool firstOut, bool secondOut,
            bool skillResolving = false)
        {
            if (!Fighting) return;
            Elapsed += dt;
            Frame.time = Elapsed;
            bool unlimited = Party && Frame.overtime;
            Frame.roundRemaining = unlimited ? Frame.roundRemaining + dt : Mathf.Max(0, Frame.roundRemaining - dt);
            if (skillResolving) return;
            bool firstLost = Frame.health[0] <= 0 || firstOut;
            bool secondLost = Frame.health[1] <= 0 || secondOut;
            if (!Party && Frame.overtime && (firstScored || secondScored))
            {
                EndRound(firstScored == secondScored ? -1 : firstScored ? 0 : 1,
                    firstScored == secondScored ? (firstLost && secondLost ? "double_ko" : "draw") : "sudden_death");
                return;
            }
            if (firstLost || secondLost)
            {
                EndRound(firstLost == secondLost ? -1 : firstLost ? 1 : 0,
                    firstLost && secondLost ? "double_ko" : firstOut || secondOut ? "ring_out" : "knockout");
                return;
            }
            if (unlimited || Frame.roundRemaining > 0) return;
            if (!Party && Frame.overtime) { EndRound(-1, "draw"); return; }
            // All HP values are integers. Cross-multiplication also handles unlike maxima.
            float lead = Frame.health[0] * Frame.maxHealth[1] - Frame.health[1] * Frame.maxHealth[0];
            if (!Party && lead != 0) { EndRound(lead > 0 ? 0 : 1, "time"); return; }
            Frame.overtime = true;
            Frame.roundRemaining = Party ? 0 : 10;
        }

        void EndRound(int winner, string reason)
        {
            Frame.roundState = "finished";
            Frame.roundRemaining = 2f;
            Frame.roundWinner = winner;
            Frame.roundReason = reason;
            string label = reason == "double_ko" ? "双方同时倒下" : reason == "ring_out" ? "推出擂台" :
                reason == "knockout" ? "KO" : reason == "time" ? "时间到 · 剩余生命比例" :
                reason == "sudden_death" ? "突然死亡 · 有效命中" : "加时平局";
            if (winner >= 0) Frame.wins[winner]++;
            Frame.roundLabel = winner < 0 && !Party ? label + " · 本回合重赛" : label;
            if (!Party && (winner < 0 || Frame.wins[winner] < 2)) return;
            Frame.matchWinner = winner;
            Frame.matchState = "finished";
            Frame.matchLabel = Party ? label : $"{Frame.wins[0]} – {Frame.wins[1]}  ·  {label}";
        }
    }
}
