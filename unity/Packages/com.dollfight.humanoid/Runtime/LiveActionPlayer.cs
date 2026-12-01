using System;
using System.IO;
using UnityEngine;

namespace DollFight
{
    public sealed class LiveActionPlayer
    {
        [Serializable]
        sealed class Clip
        {
            public string move;
            public int side;
            public float activeStart, activeEnd, duration, playSeconds;
            public float[] reach;
            public MotionFrame[] frames;
        }

        [Serializable]
        sealed class Library
        {
            public string version;
            public Clip[] clips;
        }

        static Library library;
        Clip clip, buffered;
        float started, bufferUntil, leadIn, bufferedReach;
        public int Serial { get; private set; }
        public int Side => clip?.side ?? -1;
        public bool IsKick => clip?.move == nameof(LiveMove.FrontKick) || clip?.move == nameof(LiveMove.SideKick);
        public bool ActiveWindow { get; private set; }
        public float Weight { get; private set; }
        public string Name { get; private set; }
        float EndTime => started + clip.playSeconds - leadIn;

        public static void Prepare()
        {
            if (library != null) return;
            string path = Path.Combine(Application.streamingAssetsPath, "DollFight", "live-actions.json");
            var bank = JsonUtility.FromJson<Library>(File.ReadAllText(path));
            if (bank?.version != "dollfight-live-actions-1" || bank.clips == null)
                throw new InvalidDataException("Unsupported live action library");
            foreach (var item in bank.clips)
            {
                if (item.frames == null || item.frames.Length < 3 || item.side < 0 || item.side > 1 ||
                    !(item.activeStart > 0 && item.activeEnd > item.activeStart && item.duration > item.activeEnd &&
                      item.playSeconds > 0))
                    throw new InvalidDataException("Invalid live action timing");
                foreach (var frame in item.frames)
                    if (frame == null || frame.rotations == null || frame.rotations.Length != 19)
                        throw new InvalidDataException("Invalid live action skeleton");
            }
            library = bank;
        }

        public void Reset()
        {
            clip = buffered = null;
            ActiveWindow = false;
            Weight = 0;
            Name = null;
        }

        public bool Trigger(LiveMove move, int side, float now, float reach = -1)
        {
            if (move == LiveMove.None || library == null) return false;
            string id = move.ToString();
            foreach (var candidate in library.clips)
            {
                if (candidate.move != id || candidate.side != side) continue;
                if (clip == null || now >= EndTime) { Start(candidate, now, reach); return true; }
                if (now - started + leadIn > clip.playSeconds * .66f)
                {
                    buffered = candidate;
                    bufferedReach = reach;
                    bufferUntil = now + .22f;
                }
                break;
            }
            return false;
        }

        public static float MatchLead(float[] reach, float measured, float active, float duration, float play)
        {
            float onset = play * active / duration;
            float fallback = Mathf.Min(.15f, onset * .5f);
            if (reach == null || reach.Length < 3 || measured < 0) return fallback;
            float limit = Mathf.Max(0, onset - .045f);
            float best = Mathf.Min(fallback, limit), score = float.PositiveInfinity;
            for (int i = 0; i < reach.Length; i++)
            {
                float time = play * i / (reach.Length - 1);
                if (time > limit) break;
                if (time < onset * .18f) continue;
                float cost = Mathf.Abs(reach[i] - measured) + .045f * Mathf.Abs(time - fallback) / Mathf.Max(.05f, onset);
                if (cost < score) { score = cost; best = time; }
            }
            return best;
        }

        void Start(Clip action, float now, float reach)
        {
            clip = action;
            buffered = null;
            started = now;
            // The camera already saw preparation and the beginning of the
            // strike. Enter partway through prep, while the blend starts at zero.
            leadIn = MatchLead(action.reach, reach, action.activeStart, action.duration, action.playSeconds);
            Serial++;
            string side = action.side == 0 ? "左" : "右";
            Name = side + (action.move switch {
                nameof(LiveMove.Hook) => "摆拳", nameof(LiveMove.FrontKick) => "前踢",
                nameof(LiveMove.SideKick) => "侧踹", _ => "直拳"
            });
        }

        // Live pose is laid down first. The blend weight and its derivative
        // reach zero at both boundaries, so switching layers does not snap
        // back to a stale pre-fight pose.
        public void Apply(HumanoidReplay actor, Vector3 direction, float now)
        {
            ActiveWindow = false;
            Weight = 0;
            if (clip == null) return;
            if (now >= EndTime)
            {
                if (buffered != null && now <= bufferUntil) Start(buffered, now, bufferedReach);
                else { Reset(); return; }
            }
            float elapsed = now - started;
            float phase = (elapsed + leadIn) / clip.playSeconds;
            float sourceTime = phase * clip.duration;
            Weight = Smooth(elapsed / .08f) * Smooth((EndTime - now) / (IsKick ? .23f : .16f));
            ActiveWindow = sourceTime >= clip.activeStart && sourceTime <= clip.activeEnd && Weight >= .5f;
            float index = phase * (clip.frames.Length - 1);
            int a = Mathf.FloorToInt(index);
            int b = Mathf.Min(a + 1, clip.frames.Length - 1);
            float alpha = index - a;
            MotionFrame first = clip.frames[a], second = clip.frames[b];
            Quaternion facing = Quaternion.LookRotation(direction, Vector3.up);
            var bones = actor.Bones;
            // Cache the original world angles before changing any parent.
            for (int i = 0; i < 19; i++) input[i] = bones[i].rotation;
            var shift = Vector3.Lerp(first.root, second.root, alpha);
            bones[0].position += facing * HumanoidReplay.StageToUnity(shift) * Weight;
            for (int i = 0; i < 19; i++)
            {
                if (i is 7 or 10) continue; // The final forearm and live palm solve own the wrists.
                float mask = i switch { 3 or 4 => .32f, 0 or 1 or 2 => .86f, _ => 1f };
                if (i >= 11)
                    mask = IsKick && (i < 15 ? 0 : 1) == Side ? 1f : .56f;
                var rotation = Quaternion.Slerp(first.rotations[i], second.rotations[i], alpha);
                var target = actor.FromCanonicalRotation(i, rotation, facing);
                bones[i].rotation = Quaternion.Slerp(input[i], target, Weight * mask);
            }
        }

        readonly Quaternion[] input = new Quaternion[19];

        static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3 - 2 * x);
        }
    }
}
