using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniVRM10;
using UnityEngine;

namespace DollFight
{
    [Serializable] public class MotionFrame
    {
        public float time;
        public Vector3 root;
        public Quaternion[] rotations;
        public float handClose = 0.15f;
    }

    [Serializable] public class MotionClip
    {
        public string version, coordinates, rotationSpace;
        public float fps;
        public Vector3[] rest;
        public MotionFrame[] frames;
    }

    // Apply global DELTA rotations to each model's captured T-pose bind basis.
    // Copying canonical local quaternions directly into a Humanoid hierarchy
    // would fail on extra upperChest/shoulder nodes and different bind axes.
    [DefaultExecutionOrder(10000)]
    public sealed class HumanoidReplay : MonoBehaviour
    {
        public string vrmPath;
        public TextAsset replayJson;
        public Animator existingHumanoid;
        public bool playing = true;
        [Range(0.1f, 2)] public float speed = 1;
        public float time;
        public string status = "Choose a VRM and exported replay JSON";
        public bool externallyDriven;
        [Tooltip("Local rotation smoothing for tracked hands and fingers, in 1/s.")]
        public float handSmoothing = 18f;
        // A real wrist turn-over is 180 degrees in about a fifth of a second,
        // so the ceiling has to be above 900 deg/s or the flip is the clamp and
        // not the hand. It is only a ceiling: a target that moves slowly is
        // followed at the speed it moves.
        [Tooltip("Limit on how fast the wrist may be turned, in degrees per second.")]
        public float wristTurnRate = 1100f;
        [Tooltip("A wrist target this far from the current pose has to hold before it is followed, in degrees.")]
        public float wristJumpDegrees = 100f;
        // Two packets, at the 13-30 fps the camera delivers, is 66-154 ms: long
        // enough that a single bad packet cannot clear it, short enough that a
        // turn-over is not waiting once the hand has already gone over. The
        // wait used to happen again on every frame of the turn itself, which is
        // what made the flip take seconds - see the latch below.
        [Tooltip("How long a jumped wrist target has to stay put before it is followed, in seconds.")]
        public float wristJumpConfirm = 0.12f;
        // A closed hand has no palm to measure. MediaPipe's palm frame is fitted
        // through all 21 landmarks at once, and once four fingers fold onto the
        // palm their estimate drags the normal with it: on the 2026-11-11
        // thumbs-up clip the normal flipped 180 degrees between two frames of a
        // hand that was not moving. A fist is that pose held still, so the jumps
        // arrive exactly while the user is closing and opening their hand, which
        // is the "right hand jumps once" of the 11-29 11:32 recording.
        //
        // So a wrist that is already turning is not allowed to jump while the
        // fingers are closed, and it is not allowed to latch either - the latch
        // is what makes a wrong target stick around. It keeps turning, at the
        // fraction of the rate below, which is enough for the wrist rotation a
        // fist really makes and too slow for a coin toss to read as a flip.
        [Tooltip("Wrist turn rate as a fraction of the full one while the fingers are closed.")]
        public float wristClosedRate = 0.3f;
        [Tooltip("How closed the fingers have to be before a jumped wrist target is refused.")]
        public float wristClosedGrip = 0.55f;
        [Tooltip("Set while live tracking owns the fingers, so the replay stops writing them.")]
        public bool handPoseOverridden;
        [Tooltip("Set while live tracking owns the wrists, so the replay stops writing them.")]
        public bool wristOverridden;
        public bool Ready => ready;
        public Vrm10Instance Instance => instance;
        public Transform ModelRoot => modelRoot;
        public string LoadedModelFile { get; private set; }
        public Transform[] Bones => bones;
        public Transform UpperChest => extraBones[0];
        public Transform NeckTwist => extraBones[1];
        public Transform LeftClavicle => extraBones[2];
        public Transform RightClavicle => extraBones[3];
        /// <summary>
        /// The measured shoe surface, or null when the loader did not build one
        /// (.vrm bodies). Whoever poses the skeleton outside this component needs
        /// it to keep the shoes on the floor.
        /// </summary>
        public AvatarSoleContact SoleContact => soles;
        public Quaternion BindRelativeRotation(int parentSlot, int childSlot) =>
            bindWorld != null && parentSlot >= 0 && parentSlot < bindWorld.Length &&
            childSlot >= 0 && childSlot < bindWorld.Length
                ? Quaternion.Inverse(bindWorld[parentSlot]) * bindWorld[childSlot]
                : Quaternion.identity;
        public float Duration => clip?.frames[clip.frames.Length - 1].time ?? 0;

        public static readonly HumanBodyBones[] BoneOrder = {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest,
            HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes
        };
        MotionClip clip;
        Transform modelRoot;
        Transform[] bones;
        Quaternion[] bindWorld;
        readonly Transform[] extraBones = new Transform[4];
        readonly Quaternion[] extraBinds = new Quaternion[4];
        Vrm10Instance instance;
        CancellationTokenSource cancellation;
        float rootScale;
        float bindHipHeight;
        AvatarSoleContact soles;
        readonly Vector3[] sourcePoints = new Vector3[19];
        readonly Quaternion[] sourceRotations = new Quaternion[19];
        static readonly int[] Parents = { -1, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 13, 0, 15, 16, 17 };
        float previousTime = -1;
        bool ready;
        sealed class FingerJoint
        {
            public Transform bone;
            public Quaternion bind, before;
            public Vector3 aim, hinge;
            public Vector2 flexRange;
            public int slot, from, to;
            public float maxSpread, curlAngle;
        }
        readonly FingerJoint[][] fingers = new FingerJoint[2][];
        static readonly string[] FingerSegments = { "Proximal", "Intermediate", "Distal" };
        static readonly float[] CurlAngles = { 82f, 98f, 58f };
        static readonly Vector2 ThumbFlex = new Vector2(-35f, 90f);
        static readonly Vector2 FingerMcpFlex = new Vector2(-15f, 100f);
        static readonly Vector2 FingerHingeFlex = new Vector2(0f, 105f);
        // Hand skeleton: 21 landmarks rebuilt on the wrist bone, which is the
        // end of the arm the body tracker already poses.
        const int HandPointCount = 21;
        static readonly int[][] HandChains = {
            new[] { 0, 1, 2, 3, 4 }, new[] { 0, 5, 6, 7, 8 }, new[] { 0, 9, 10, 11, 12 },
            new[] { 0, 13, 14, 15, 16 }, new[] { 0, 17, 18, 19, 20 }
        };
        static readonly string[] HandFingers = { "Thumb", "Index", "Middle", "Ring", "Little" };
        readonly Transform[] handRoots = new Transform[2];
        readonly Vector3[] handLocalX = new Vector3[2];
        readonly Vector3[] handLocalY = new Vector3[2];
        readonly Vector3[] handLocalZ = new Vector3[2];
        readonly bool[] hasPalm = new bool[2];
        readonly Vector3[] forearmAxes = new Vector3[2];
        readonly Quaternion[] forearmBase = new Quaternion[2];
        readonly bool[] forearmRollApplied = new bool[2], palmFiltered = new bool[2];
        readonly float[] forearmRoll = new float[2], previousTwist = new float[2];
        readonly Quaternion[] filteredPalm = new Quaternion[2];
        readonly Quaternion[] handLocalBinds = new Quaternion[2];
        readonly float[] handRolls = new float[2];
        // A wrist target that arrived as a jump rather than as a movement: held
        // here until it has asked for the same thing long enough to be a pose.
        readonly Quaternion[] wristPending = new Quaternion[2];
        readonly float[] wristPendingFor = new float[2];
        readonly bool[] wristPendingValid = new bool[2];
        // A turn-over that has been confirmed. While this is set the hand keeps
        // following that one target instead of re-arming the confirm on every
        // frame it is still far from it - which is what made a 180 degree flip
        // advance one wristTurnRate step per wristJumpConfirm and take seconds.
        readonly Quaternion[] wristLatched = new Quaternion[2];
        readonly bool[] wristLatch = new bool[2];
        readonly int[] wristHeld = new int[2];
        // How far the hand actually got from what the tracker asked for, in
        // degrees, and how far the middle fingertip sits out of the palm plane
        // (0 straight, 90 folded into the palm). Two numbers that tell "the
        // fingers are following the camera" apart from "something else is
        // holding this hand in a fist" without having to look at a 20 pixel
        // glove on a 1440p screen.
        readonly float[] handAimError = new float[2];
        readonly float[] handFingerBend = new float[2];
        // The avatars in this project leave the finger slots of their Humanoid
        // avatar empty, so Animator.GetBoneTransform returns null for every
        // finger even though the bones exist. Keep a name index to fall back on.
        System.Collections.Generic.Dictionary<string, Transform> bonesByName;
        Transform[] restNodes;
        Vector3[] restPositions;
        Quaternion[] restRotations;

        async void Start()
        {
            if (externallyDriven) return;
            await LoadAsync(vrmPath, replayJson != null ? replayJson.text : null);
        }

        public Task LoadAsync(string modelPath, string json) => LoadRig(modelPath, json, false);

        public Task LoadLiveAsync(string modelPath) => LoadRig(modelPath, null, true);

        async Task LoadRig(string modelPath, string json, bool live)
        {
            cancellation = new CancellationTokenSource();
            try
            {
                if (!live)
                {
                    if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException("Assign an exported Unity replay JSON");
                    clip = JsonUtility.FromJson<MotionClip>(json);
                    ValidateClip(clip);
                }
                Animator animator = existingHumanoid;
                if (animator == null)
                {
                    if (!File.Exists(modelPath)) throw new FileNotFoundException("Choose a local .vrm file", modelPath);
                    instance = await Vrm10.LoadPathAsync(modelPath,
                        controlRigGenerationOption: ControlRigGenerationOption.None,
                        showMeshes: true, ct: cancellation.Token,
                        // Own the job buffers with this avatar. The shared service
                        // defers removal across scene reloads after disposing them.
                        springboneRuntime: new Vrm10FastSpringboneRuntimeStandalone());
                    if (cancellation.IsCancellationRequested) { if (instance != null) Destroy(instance.gameObject); return; }
                    if (instance == null) throw new InvalidOperationException("UniVRM returned no model");
                    instance.transform.SetParent(transform, false);
                    // Own body pose, then explicitly process VRM constraints,
                    // expressions and native job-based hair springs once.
                    instance.UpdateType = Vrm10Instance.UpdateTypes.None;
                    animator = instance.GetComponent<Animator>();
                }
                Bind(animator);
                LoadedModelFile=instance!=null?Path.GetFileName(modelPath):null;
                BindHandSkeletons(animator);
                restNodes = modelRoot.GetComponentsInChildren<Transform>();
                restPositions = Array.ConvertAll(restNodes, t => t.localPosition);
                restRotations = Array.ConvertAll(restNodes, t => t.localRotation);
                ready = true;
                status = live ? "19/19 Humanoid bones bound for live tracking" : "19/19 Humanoid bones bound; deterministic replay";
                if (!live) Apply(0);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                status = error.Message; Debug.LogException(error, this);
                if (externallyDriven) throw;
            }
        }

        public static void ValidateClip(MotionClip value)
        {
            if (value == null || value.version != "dollfight-humanoid-1" ||
                value.coordinates != "stage_rh_y_up_meters" ||
                value.rotationSpace != "global_delta_from_canonical_t_pose" ||
                value.rest == null || value.rest.Length != 19 || value.frames == null || value.frames.Length < 2)
                throw new ArgumentException("Unsupported replay format / coordinate space");
            float previous = -1;
            foreach (MotionFrame frame in value.frames)
            {
                if (frame == null || frame.time <= previous || float.IsNaN(frame.time) ||
                    float.IsInfinity(frame.time) || frame.rotations == null || frame.rotations.Length != 19)
                    throw new ArgumentException("Invalid frame timestamps or rotation count");
                foreach (Quaternion q in frame.rotations)
                    if (float.IsNaN(q.x + q.y + q.z + q.w) || float.IsInfinity(q.x + q.y + q.z + q.w) ||
                        Mathf.Abs(q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w - 1) > 0.01f)
                        throw new ArgumentException("Invalid unit quaternion");
                if (float.IsNaN(frame.root.sqrMagnitude) || float.IsInfinity(frame.root.sqrMagnitude))
                    throw new ArgumentException("Invalid root position");
                previous = frame.time;
            }
            if (!(value.rest[0].y > 0.2f && value.rest[0].y < 2.5f))
                throw new ArgumentException("Invalid meter-scale rest pose");
        }

        void Bind(Animator animator)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
                throw new ArgumentException("Avatar must be a valid Unity Humanoid in its imported T-pose");
            animator.enabled = false;
            modelRoot = animator.transform;
            CacheBoneNames();
            bones = new Transform[19];
            bindWorld = new Quaternion[19];
            for (int i = 0; i < 19; i++)
            {
                bones[i] = animator.GetBoneTransform(BoneOrder[i]);
                if (bones[i] == null) throw new ArgumentException("Missing mapped bone: " + BoneOrder[i]);
                bindWorld[i] = Quaternion.Inverse(modelRoot.rotation) * bones[i].rotation;
            }
            extraBones[0] = BodyOrNamed(animator, HumanBodyBones.UpperChest, "UpperChest");
            extraBones[1] = FindBone("Neck_Twist_A");
            extraBones[2] = BodyOrNamed(animator, HumanBodyBones.LeftShoulder, "LeftShoulder");
            extraBones[3] = BodyOrNamed(animator, HumanBodyBones.RightShoulder, "RightShoulder");
            for (int i = 0; i < extraBones.Length; i++)
                if (extraBones[i] != null) extraBinds[i] = extraBones[i].localRotation;
            bindHipHeight = transform.InverseTransformPoint(bones[0].position).y;
            float targetLeg = (Vector3.Distance(bones[11].position, bones[12].position) +
                Vector3.Distance(bones[12].position, bones[13].position) +
                Vector3.Distance(bones[15].position, bones[16].position) +
                Vector3.Distance(bones[16].position, bones[17].position)) * 0.5f;
            float sourceLeg = clip == null ? targetLeg : (Vector3.Distance(clip.rest[11], clip.rest[12]) +
                Vector3.Distance(clip.rest[12], clip.rest[13]) +
                Vector3.Distance(clip.rest[15], clip.rest[16]) +
                Vector3.Distance(clip.rest[16], clip.rest[17])) * 0.5f;
            rootScale = targetLeg / sourceLeg;
            if (!(rootScale > 0.1f && rootScale < 5f)) throw new ArgumentException("Check avatar height and model root scale");
            if (existingHumanoid != null)
            {
                soles = new AvatarSoleContact(modelRoot, bones);
                bindHipHeight += soles.RestFloorOffset;
            }
        }

        // UniVRM 1.0 imports glTF with X reflection, not generic glTF Z
        // reflection. Motion and bind skeleton MUST use the same convention.
        public static Quaternion StageToUnity(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);
        public static Vector3 StageToUnity(Vector3 p) => new Vector3(-p.x, p.y, p.z);

        public static Vector3 MapRoot(Vector3 root, float sourceHip, float targetHip, float legRatio)
        {
            Vector3 position = StageToUnity(root);
            // Arena travel is in metres, independent of an FBX's import scale.
            // Only vertical crouch/jump displacement follows leg proportions.
            position.y = targetHip + (root.y - sourceHip) * legRatio;
            return position;
        }

        void LateUpdate()
        {
            if (!ready || externallyDriven || clip == null) return;
            float duration = clip.frames[clip.frames.Length - 1].time;
            if (playing) time = Mathf.Repeat(time + Time.deltaTime * speed, duration);
            Apply(time);
            ProcessSecondary();
        }

        public void Apply(float seconds)
        {
            if (!ready || clip == null) return;
            RemoveForearmRoll();
            // Clips contain no keys for the optional joints. Release any live
            // deformation before evaluating the clip's 19 global targets.
            for (int i = 0; i < extraBones.Length; i++)
                if (extraBones[i] != null) extraBones[i].localRotation = extraBinds[i];
            int low = 0, high = clip.frames.Length - 1;
            while (low < high) { int m = (low + high + 1) / 2; if (clip.frames[m].time <= seconds) low = m; else high = m - 1; }
            MotionFrame a = clip.frames[low], b = clip.frames[Math.Min(low + 1, clip.frames.Length - 1)];
            float alpha = b.time > a.time ? Mathf.Clamp01((seconds - a.time) / (b.time - a.time)) : 0;
            bones[0].position = transform.TransformPoint(MapRoot(Vector3.Lerp(a.root, b.root, alpha), clip.rest[0].y, bindHipHeight, rootScale));
            sourcePoints[0] = Vector3.Lerp(a.root, b.root, alpha);
            for (int i = 0; i < 19; i++)
            {
                sourceRotations[i] = Quaternion.Slerp(a.rotations[i], b.rotations[i], alpha);
                // LeftHand is 7 and RightHand is 10. Writing them while the
                // live tracker is aiming them is not a conflict the tracker can
                // win: this runs every frame and resets the wrist to the clip's,
                // and the tracker only nudges it a fraction of the way per frame
                // (1 - exp(-18 * dt), which is 13 % at 130 fps). The pose on
                // screen therefore settles at 87 % replay and 13 % tracking - a
                // hand that follows a gesture an eighth of the way and no
                // further. The same defect, one level up, as the per-frame reset
                // that used to hold fists at 26 %.
                if (!(wristOverridden && (i == 7 || i == 10)))
                    bones[i].rotation = modelRoot.rotation * StageToUnity(sourceRotations[i]) * bindWorld[i];
                if (i > 0) sourcePoints[i] = sourcePoints[Parents[i]] + sourceRotations[Parents[i]] * (clip.rest[i] - clip.rest[Parents[i]]);
            }
            float delta = seconds - previousTime;
            soles?.Apply(sourcePoints, clip.rest, rootScale, Mathf.Clamp(delta, 1f / 120, 0.1f), previousTime < 0 || delta < 0 || delta > 0.2f);
            previousTime = seconds;
            float close = Mathf.Clamp01(Mathf.Lerp(a.handClose, b.handClose, alpha));
            // The replay has a hand pose of its own - a constant curl taken from
            // the clip - and it used to write it unconditionally. Once the live
            // tracker drives the fingers there are two writers for the same
            // fifteen bones, and which one the frame ends with depends on the
            // execution order of two unrelated components. Suppressing it here
            // makes the live pose the only writer while it is live, instead of
            // the last one to run.
            if (handPoseOverridden) return;
            foreach (var hand in fingers)
                foreach (var joint in hand)
                    joint.bone.localRotation = joint.bind *
                        Quaternion.AngleAxis((.08f + close) * joint.curlAngle, joint.hinge);
        }
        public void ProcessSecondary() { if (ready && instance != null) instance.Runtime.Process(); }

        public void RestoreBindPose()
        {
            ResetHandRoll();
            for (int i = 0; i < restNodes.Length; i++)
            {
                restNodes[i].localPosition = restPositions[i];
                restNodes[i].localRotation = restRotations[i];
            }
            // Measure the shoes here, not at first use. The loader builds this
            // for a prefab body while the model is still in its imported pose;
            // a .vrm arrives without one, and the call that would have built it
            // ran on whichever frame of the replay clip happened to be first.
            // A clip frame is not a pose the shoe was modelled in - this clip
            // rolls its feet 17 to 29 degrees - so the sole direction it kept
            // was the clip's roll, and every later levelling pass aimed for it.
            // Restoring the bind pose is the one moment the model is guaranteed
            // to be standing the way it was authored.
            if (soles == null && modelRoot != null && bones != null)
            {
                try { soles = new AvatarSoleContact(modelRoot, bones); }
                catch (System.ArgumentException) { soles = null; }
            }
        }

        public void ResetSecondary()
        {
            if (ready && instance != null) instance.Runtime.SpringBone.RestoreInitialTransform();
        }

        public bool FingersReady => ready && CurlBoneCount > 0;

        // Version 1 uses the same anatomical hinge as the 21-landmark solver.
        // Negative slots leave the corresponding finger alone.
        public void ApplyFingerCurls(float[] curls)
        {
            if (!FingersReady || curls == null || curls.Length < 30) return;
            foreach (var hand in fingers)
                foreach (var joint in hand)
                {
                    float curl = curls[joint.slot];
                    if (curl < 0f) continue;
                    float angle = Mathf.Lerp(.06f, 1f, Mathf.Clamp01(curl)) * joint.curlAngle;
                    joint.bone.localRotation = joint.bind * Quaternion.AngleAxis(angle, joint.hinge);
                }
        }
        void CacheBoneNames()
        {
            bonesByName = new System.Collections.Generic.Dictionary<string, Transform>();
            foreach (Transform node in modelRoot.GetComponentsInChildren<Transform>(true))
            {
                string key = NormaliseBoneName(node.name);
                // "Left_IndexDistalEnd" is a leaf marker, not a finger joint.
                if (key.Length == 0 || key.EndsWith("end", StringComparison.Ordinal)) continue;
                if (!bonesByName.ContainsKey(key)) bonesByName[key] = node;
            }
        }

        static string NormaliseBoneName(string value)
        {
            var builder = new System.Text.StringBuilder(value.Length);
            foreach (char c in value)
                if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
            return builder.ToString();
        }

        Transform FindBone(string name)
        {
            if (bonesByName == null || string.IsNullOrEmpty(name)) return null;
            return bonesByName.TryGetValue(NormaliseBoneName(name), out Transform node) ? node : null;
        }

        Transform BodyOrNamed(Animator animator, HumanBodyBones id, string fallback)
        {
            Transform mapped = animator.GetBoneTransform(id);
            return mapped != null ? mapped : FindBone(fallback);
        }

        Transform FingerBone(Animator animator, string side, string finger, string suffix)
        {
            if (Enum.TryParse(side + finger + suffix, out HumanBodyBones id))
            {
                Transform mapped = animator.GetBoneTransform(id);
                if (mapped != null) return mapped;
            }
            Transform node = FindBone(side + finger + suffix);
            // Tripo exports the little finger as "Pinky"; Unity calls it Little.
            if (node == null && finger == "Little") node = FindBone(side + "Pinky" + suffix);
            if (node == null && finger == "Pinky") node = FindBone(side + "Little" + suffix);
            return node;
        }

        static Vector3 TipDirection(Transform distal, Vector3 fallback)
        {
            foreach (Transform child in distal)
            {
                string name = NormaliseBoneName(child.name);
                Vector3 offset = child.position - distal.position;
                if ((name.EndsWith("distalend", StringComparison.Ordinal) || name == "end") &&
                    offset.sqrMagnitude > 1e-10f) return offset;
            }
            return fallback;
        }

        void BindHandSkeletons(Animator animator)
        {
            HandBoneCount = CurlBoneCount = 0;
            for (int side = 0; side < 2; side++)
            {
                int fore = side == 0 ? 6 : 9;
                Transform hand = handRoots[side] = bones[fore + 1];
                string prefix = side == 0 ? "Left" : "Right";
                var index = FingerBone(animator, prefix, "Index", "Proximal");
                var middle = FingerBone(animator, prefix, "Middle", "Proximal");
                var little = FingerBone(animator, prefix, "Little", "Proximal");
                Vector3 arm = (hand.position - bones[fore].position).normalized;
                Vector3 along = middle != null ? (middle.position - hand.position).normalized : arm;
                Vector3 across = index != null && little != null ? little.position - index.position : Vector3.zero;
                Vector3 normal = Vector3.Cross(across.normalized, along).normalized;
                hasPalm[side] = middle != null && along.sqrMagnitude > .5f && normal.sqrMagnitude > .5f;
                // Sparse rigs can still use v1 curls even without all three knuckles.
                if (!hasPalm[side]) normal = modelRoot.up * (side == 0 ? 1f : -1f);
                Vector3 palm = normal * (side == 0 ? -1f : 1f);
                handLocalX[side] = hand.InverseTransformDirection(Vector3.Cross(along, normal).normalized);
                handLocalY[side] = hand.InverseTransformDirection(along);
                handLocalZ[side] = hand.InverseTransformDirection(normal);
                handLocalBinds[side] = hand.localRotation;
                forearmAxes[side] = bones[fore].InverseTransformDirection(arm);

                var bound = new System.Collections.Generic.List<FingerJoint>(15);
                var chain = new Transform[3];
                for (int f = 0; f < HandFingers.Length; f++)
                {
                    for (int k = 0; k < 3; k++) chain[k] = FingerBone(animator, prefix, HandFingers[f], FingerSegments[k]);
                    Transform previous = null;
                    for (int k = 0; k < 3; k++)
                    {
                        var bone = chain[k];
                        if (bone == null) continue;
                        int next = k + 1;
                        while (next < 3 && chain[next] == null) next++;
                        Vector3 direction = next < 3 ? chain[next].position - bone.position :
                            TipDirection(bone, previous != null ? bone.position - previous.position : along);
                        previous = bone;
                        direction.Normalize();
                        // Thumb opposition travels across the palm towards the middle finger.
                        Vector3 fold = f == 0 ? Vector3.ProjectOnPlane(along, direction).normalized + .35f * palm : palm;
                        Vector3 hinge = Vector3.Cross(direction, fold).normalized;
                        if (hinge.sqrMagnitude < .5f) continue;
                        bound.Add(new FingerJoint {
                            bone = bone, bind = bone.localRotation, aim = bone.InverseTransformDirection(direction),
                            hinge = bone.InverseTransformDirection(hinge), slot = side * 15 + f * 3 + k,
                            flexRange = f == 0 ? ThumbFlex : (k == 0 ? FingerMcpFlex : FingerHingeFlex),
                            maxSpread = k == 0 ? (f == 0 ? 45f : 20f) : 0f,
                            curlAngle = f == 0 ? 32f : CurlAngles[k],
                            from = HandChains[f][k + 1], to = HandChains[f][next + 1]
                        });
                    }
                }
                fingers[side] = bound.ToArray();
                CurlBoneCount += bound.Count;
                if (hasPalm[side]) HandBoneCount += bound.Count;
            }
            if (HandBoneCount == 0) Debug.LogWarning("No anatomical hand frame on " + name, this);
        }

        public bool HandsReady => ready && HandBoneCount > 0;
        public int HandBoneCount { get; private set; }
        public int CurlBoneCount { get; private set; }

        /// <summary>
        /// Signed axial rotation shared by the forearm and wrist, in degrees.
        /// Exposed for diagnostics: if this does not move while the palm turns,
        /// the sender's basis is not reaching this hand.
        /// </summary>
        public float HandRollDegrees(bool isLeft) { return handRolls[isLeft ? 0 : 1]; }

        /// <summary>
        /// Frames this wrist asked for a target that was a jump rather than a
        /// movement, and was held instead of chased. A number that keeps climbing
        /// while the hand is held still is the sender's palm side flipping; a
        /// number at zero means the pose arrived smoothly and the guard never
        /// fired. Exposed so the status file can tell those two apart.
        /// </summary>
        public int WristHeldFrames(bool isLeft) { return wristHeld[isLeft ? 0 : 1]; }

        /// <summary>
        /// Rebuilds 21 tracked hand joints on the wrist bone and aims every
        /// finger bone at its target. Points are in the hand's own frame,
        /// normalised by palm length, so the same data drives any avatar size.
        /// </summary>
        /// <param name="humanX">Index knuckle to little knuckle, in world space.</param>
        /// <param name="humanY">Wrist to middle knuckle, in world space.</param>
        /// <param name="humanZ">
        /// x cross y in world space - the palm normal on a right hand, the back
        /// of the hand on a left - or <c>Vector3.zero</c> when the sender has no
        /// wrist rotation. <see cref="BindHandSkeletons"/> builds the avatar's
        /// frame the same way from its own knuckles, so the two cancel; only the
        /// sign in depth has to be right, and the sender takes that from the
        /// picture rather than from the previous frame. The 21 joints live inside
        /// the hand's own frame, so they cannot say how the whole hand is
        /// oriented; the three axes supply exactly that, and drive the wrist in
        /// all three degrees of freedom instead of only the roll around the
        /// forearm.
        /// </param>
        /// <param name="grip">
        /// How closed the fingers are, 0 open to 1 a fist, from the curls in the
        /// same packet. It is not used to pose anything - it says how much the
        /// palm frame can be believed, because a closed hand hides the palm and
        /// the fit then reports the normal from wherever the folded fingers
        /// dragged it.
        /// </param>
        public void ApplyHandSkeleton(bool isLeft, Vector3[] points,
                                      Vector3 humanX, Vector3 humanY, Vector3 humanZ,
                                      float grip = 0f)
        {
            ApplyHandSkeleton(isLeft, points, humanX, humanY, humanZ, grip, Time.deltaTime);
        }

        public void ApplyHandSkeleton(bool isLeft, Vector3[] points, Vector3 humanX, Vector3 humanY,
                                      Vector3 humanZ, float grip, float deltaTime)
        {
            int side = isLeft ? 0 : 1;
            if (!HandsReady || !hasPalm[side] || points == null || points.Length < HandPointCount) return;
            Transform hand = handRoots[side];
            float t = 1f - Mathf.Exp(-Mathf.Max(.01f, handSmoothing) * deltaTime);
            if (RetargetRotation.TryFrame(humanZ, humanY, out var measured))
                PosePalm(side, measured, grip, deltaTime, t);

            Vector3 x = hand.rotation * handLocalX[side];
            Vector3 y = hand.rotation * handLocalY[side];
            Vector3 z = hand.rotation * handLocalZ[side];
            var joints = fingers[side];
            // Evaluate the entire target hierarchy before filtering. A child reads
            // the intended parent pose, including on the first frame of a fist.
            foreach (var joint in joints)
            {
                var bone = joint.bone;
                joint.before = bone.localRotation;
                Vector3 offset = points[joint.to] - points[joint.from];
                if (offset.sqrMagnitude < 1e-10f) continue;
                Vector3 desired = (x * offset.x + y * offset.y + z * offset.z).normalized;
                Vector3 d = Quaternion.Inverse(bone.parent.rotation * joint.bind) * desired;
                Vector3 bend = Vector3.Cross(joint.hinge, joint.aim);
                float flex = Mathf.Atan2(Vector3.Dot(d, bend), Vector3.Dot(d, joint.aim)) * Mathf.Rad2Deg;
                Quaternion rotation = Quaternion.AngleAxis(Mathf.Clamp(flex, joint.flexRange.x, joint.flexRange.y), joint.hinge);
                if (joint.maxSpread > 0f)
                {
                    float spread = Mathf.Asin(Mathf.Clamp(Vector3.Dot(d, joint.hinge), -1f, 1f)) * Mathf.Rad2Deg;
                    Vector3 aim = rotation * (Quaternion.AngleAxis(Mathf.Clamp(spread, -joint.maxSpread, joint.maxSpread), -bend) * joint.aim);
                    rotation = Quaternion.FromToRotation(joint.aim, aim);
                }
                bone.localRotation = joint.bind * rotation;
            }
            float residual = 0f;
            int count = 0;
            foreach (var joint in joints)
            {
                var bone = joint.bone;
                bone.localRotation = Quaternion.Slerp(joint.before, bone.localRotation, t);
                Vector3 offset = points[joint.to] - points[joint.from];
                if (offset.sqrMagnitude < 1e-10f) continue;
                Vector3 current = bone.rotation * joint.aim;
                residual += Vector3.Angle(current, x * offset.x + y * offset.y + z * offset.z);
                count++;
                if (joint.to == 12) handFingerBend[side] = Vector3.Angle(current, y);
            }
            handAimError[side] = count > 0 ? residual / count : 0f;
            if (count == 0) handFingerBend[side] = 0f;
        }

        void PosePalm(int side, Quaternion measured, float grip, float dt, float t)
        {
            RemoveForearmRoll(side);
            Transform fore = bones[side == 0 ? 6 : 9], hand = handRoots[side];
            Quaternion neutral = hand.parent.rotation * handLocalBinds[side];
            Quaternion palmFrame = Quaternion.LookRotation(handLocalZ[side], handLocalY[side]);
            Quaternion target = measured * Quaternion.Inverse(palmFrame);
            // Express the complete change in the untwisted forearm's frame.
            Quaternion intoFore = Quaternion.Inverse(fore.rotation);
            Quaternion neutralInFore = intoFore * neutral;
            Quaternion requested = (intoFore * target) * Quaternion.Inverse(neutralInFore);
            if (!palmFiltered[side])
            {
                filteredPalm[side] = (intoFore * hand.rotation) * Quaternion.Inverse(neutralInFore);
                palmFiltered[side] = true;
            }
            float step = Quaternion.Angle(filteredPalm[side], requested);
            if (FollowWrist(side, requested, step, grip, dt))
            {
                float rate = wristTurnRate * Mathf.Lerp(1f, wristClosedRate, Mathf.InverseLerp(.2f, .9f, grip));
                float allowed = step > 1e-4f ? rate * dt / step : 1f;
                filteredPalm[side] = Quaternion.Slerp(filteredPalm[side], requested, Mathf.Min(t, allowed));
            }

            Vector3 axis = forearmAxes[side];
            Quaternion delta = filteredPalm[side];
            float twist = RetargetRotation.TwistDegrees(delta, axis, previousTwist[side]);
            previousTwist[side] = Mathf.Clamp(twist, -180f, 180f);
            Quaternion swing = delta * Quaternion.AngleAxis(-twist, axis);
            forearmRoll[side] = Mathf.Clamp(.68f * twist, -85f, 85f);
            float wrist = Mathf.Clamp(.32f * twist, -25f, 25f);
            Quaternion limited = swing * Quaternion.AngleAxis(forearmRoll[side] + wrist, axis);
            Quaternion world = fore.rotation * limited * neutralInFore;
            ApplyForearmRoll(side);
            hand.rotation = world;
            handRolls[side] = forearmRoll[side] + wrist;
        }

        bool FollowWrist(int side, Quaternion target, float step, float grip, float dt)
        {
            if (wristLatch[side])
            {
                if (Quaternion.Angle(wristLatched[side], target) > 60f)
                {
                    wristLatch[side] = wristPendingValid[side] = false;
                    wristPendingFor[side] = 0f;
                    wristHeld[side]++;
                    return false;
                }
                if (step <= wristJumpDegrees * .5f) wristLatch[side] = wristPendingValid[side] = false;
                return true;
            }
            if (step <= wristJumpDegrees) { wristPendingValid[side] = false; return true; }
            wristHeld[side]++;
            if (grip >= wristClosedGrip) { wristPendingValid[side] = false; return false; }
            if (!wristPendingValid[side] || Quaternion.Angle(wristPending[side], target) > 45f)
            {
                wristPending[side] = target;
                wristPendingFor[side] = 0f;
                wristPendingValid[side] = true;
            }
            else wristPendingFor[side] += dt;
            if (wristPendingFor[side] < wristJumpConfirm) return false;
            wristLatched[side] = target;
            wristLatch[side] = true;
            wristHeld[side] = 0;
            return true;
        }

        // Body and replay both author an untwisted forearm. Remove the last
        // overlay before either writer, then reapply it even on a held hand.
        public void RemoveForearmRoll()
        {
            for (int side = 0; side < 2; side++) RemoveForearmRoll(side);
        }

        void RemoveForearmRoll(int side)
        {
            if (!forearmRollApplied[side]) return;
            bones[side == 0 ? 6 : 9].localRotation = forearmBase[side];
            forearmRollApplied[side] = false;
        }

        public void ApplyHeldForearmRoll()
        {
            for (int side = 0; side < 2; side++) ApplyForearmRoll(side);
        }

        void ApplyForearmRoll(int side)
        {
            if (forearmRollApplied[side] || Mathf.Abs(forearmRoll[side]) < .001f) return;
            Transform fore = bones[side == 0 ? 6 : 9];
            forearmBase[side] = fore.localRotation;
            fore.localRotation = forearmBase[side] * Quaternion.AngleAxis(forearmRoll[side], forearmAxes[side]);
            forearmRollApplied[side] = true;
        }
        /// <summary>Mean angle, in degrees, between the finger bones and the tracked aim.</summary>
        public float HandAimError(bool isLeft) { return handAimError[isLeft ? 0 : 1]; }

        /// <summary>Middle fingertip's angle out of the palm plane: 0 straight, 90 folded.</summary>
        public float HandFingerBend(bool isLeft) { return handFingerBend[isLeft ? 0 : 1]; }

        /// <summary>Drops the wrist roll so the next frame re-derives it from scratch.</summary>
        public void ResetHandRoll()
        {
            RemoveForearmRoll();
            for (int i = 0; i < 2; i++)
            {
                handRolls[i] = forearmRoll[i] = previousTwist[i] = wristPendingFor[i] = 0f;
                wristPendingValid[i] = wristLatch[i] = palmFiltered[i] = false;
                wristHeld[i] = 0;
            }
        }

        public void RelaxHand(bool isLeft)
        {
            int side = isLeft ? 0 : 1;
            if (!HandsReady || !hasPalm[side]) return;
            float t = 1f - Mathf.Exp(-8f * Time.deltaTime);
            RemoveForearmRoll(side);
            forearmRoll[side] = Mathf.Lerp(forearmRoll[side], 0f, t);
            palmFiltered[side] = wristPendingValid[side] = wristLatch[side] = false;
            previousTwist[side] = handRolls[side] = Mathf.Lerp(handRolls[side], 0f, t);
            ApplyForearmRoll(side);
            Transform hand = handRoots[side];
            hand.localRotation = Quaternion.Slerp(hand.localRotation, handLocalBinds[side], t);
            foreach (var joint in fingers[side])
                joint.bone.localRotation = Quaternion.Slerp(joint.bone.localRotation, joint.bind, t);
        }
        void OnDestroy()
        {
            ready = false;
            cancellation?.Cancel();
            cancellation?.Dispose();
            if (instance != null) Destroy(instance.gameObject);
        }
    }
}
