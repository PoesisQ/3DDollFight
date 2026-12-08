using System;
using UnityEngine;

namespace DollFight
{
    // Serialized field names also form part of the replay format.
    [Serializable]
    public sealed class DuelMatchStats
    {
        [SerializeField] internal int maxCombo, parries, perfectDodges, headshots, guardBreaks;
        [SerializeField] internal int totalDamage, damageTaken, punchAttempts, punchHits;

        public int MaxCombo => maxCombo;
        public int Parries => parries;
        public int PerfectDodges => perfectDodges;
        public int Headshots => headshots;
        public int GuardBreaks => guardBreaks;
        public int TotalDamage => totalDamage;
        public int DamageTaken => damageTaken;
        public int PunchAttempts => punchAttempts;
        public int PunchHits => punchHits;
        public float PunchAccuracy => punchAttempts > 0 ? (float)punchHits / punchAttempts : 0f;

        public string Title(bool winner)
        {
            if (winner && damageTaken == 0) return "无伤完胜";
            if (parries >= 2 && parries >= perfectDodges && parries >= headshots) return "铁壁神挡";
            if (perfectDodges >= 2 && perfectDodges >= headshots) return "闪避大师";
            if (headshots >= 2) return "爆头专家";
            if (guardBreaks > 0) return "破盾先锋";
            if (punchAttempts >= 5 && PunchAccuracy < .4f) return "乱拳宗师";
            if (maxCombo >= 3) return "连击达人";
            if (punchHits >= 3 && PunchAccuracy >= .75f) return "拳拳到肉";
            if (punchHits == 0 && totalDamage >= 20) return "深藏绝招";
            return winner ? "擂台赢家" : "擂台斗士";
        }
    }
}
