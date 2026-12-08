using System.IO;
using UnityEngine;

namespace DollFight
{
    // The elbow and knee define a bending plane. Preserve the avatar's bind-pose roll
    // in that plane, including on the frame when a limb is nearly straight.
    sealed class DuelPerformanceRig
    {
        readonly HumanoidReplay actor;
        readonly Transform[] bones;
        readonly Quaternion[] bind = new Quaternion[19];
        readonly Vector3[] rest = new Vector3[19];
        readonly float[] fingerShape = new float[30];
        readonly Transform[] knuckles = new Transform[2];
        readonly float[] knuckleLength = new float[2], ankleClearance = new float[2];
        readonly Transform[] shoulders = new Transform[2];
        readonly Quaternion[] shoulderRest = new Quaternion[2];
        // Previous-frame values stay immutable throughout both the pose and contact solves.
        // Store them in the parent frame so the attacker's flip can rotate freely.
        readonly float[] flexion = new float[19], lastFlexion = new float[19];
        readonly Vector3[] axes = new Vector3[19], lastAxes = new Vector3[19];
        readonly Vector3[] poles = new Vector3[19], lastPoles = new Vector3[19];
        readonly Quaternion[] rotations = new Quaternion[19], lastRotations = new Quaternion[19];
        float lastTime = -1, sampleStep;
        Quaternion body, chest, heading;
        public readonly float Scale, HipHeight, Floor;
        public Vector3 Hip => bones[0].position;
        public Vector3 Joint(int index) => bones[index].position;
        public Vector3 Forward => heading * Vector3.forward;
        public float ArmReach(bool left)
        {
            int i = left ? 5 : 8;
            return (rest[i+1]-rest[i]).magnitude + (rest[i+2]-rest[i+1]).magnitude;
        }

        public DuelPerformanceRig(HumanoidReplay source)
        {
            actor = source;
            bones = source.Bones;
            Floor = source.transform.position.y;
            source.RestoreBindPose();
            Vector3 across = Vector3.ProjectOnPlane(bones[8].position - bones[5].position, Vector3.up);
            Quaternion neutral = Quaternion.LookRotation(Vector3.Cross(across.normalized, Vector3.up));
            Quaternion inverse = Quaternion.Inverse(neutral);
            for (int i = 0; i < bones.Length; i++)
            {
                rest[i] = inverse * (bones[i].position - Hip);
                bind[i] = inverse * bones[i].rotation;
            }
            Scale = Mathf.Clamp(Vector3.Distance(rest[0], rest[3]) / .52f, .68f, 1.45f);
            HipHeight = Hip.y - (actor.SoleContact?.LowestSole() ?? Mathf.Min(Joint(13).y, Joint(17).y) - .065f * Scale);
            for (int side = 0; side < 2; side++)
            {
                float shoe = actor.SoleContact?.SoleHeight(side) ?? Joint(side==0 ? 13 : 17).y-.065f*Scale;
                ankleClearance[side] = Joint(side==0 ? 13 : 17).y - shoe;
                knuckleLength[side] = .065f*Scale;
            }
            var animator = actor.ModelRoot.GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return;
            shoulders[0] = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            shoulders[1] = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            knuckles[0] = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            knuckles[1] = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            for (int i = 0; i < 2; i++)
            {
                if (shoulders[i] != null) shoulderRest[i] = shoulders[i].localRotation;
                if (knuckles[i] != null)
                    knuckleLength[i] = Vector3.Distance(knuckles[i].position, Joint(i==0 ? 7 : 10));
            }
        }

        public void BeginSample(float time)
        {
            if (Mathf.Abs(time - lastTime) < .000001f) return;
            sampleStep = lastTime >= 0 && time > lastTime && time-lastTime <= .33f ? time-lastTime : 0;
            if (sampleStep > 0)
            {
                System.Array.Copy(axes, lastAxes, axes.Length);
                System.Array.Copy(flexion, lastFlexion, flexion.Length);
                System.Array.Copy(poles, lastPoles, poles.Length);
                System.Array.Copy(rotations, lastRotations, rotations.Length);
            }
            lastTime = time;
        }

        public void Frame(Vector3 hip, Vector3 forward, Vector3 turn, Vector3 spine, Vector3 head)
        {
            heading = Quaternion.AngleAxis(turn.y, Vector3.up) * Quaternion.LookRotation(forward);
            body = heading * Quaternion.Euler(turn.x, 0, turn.z);
            chest = body * Quaternion.Euler(spine);
            for (int i = 0; i < shoulders.Length; i++)
                if (shoulders[i] != null) shoulders[i].localRotation = shoulderRest[i];
            bones[0].SetPositionAndRotation(hip, body * bind[0]);
            bones[1].rotation = body * Quaternion.Euler(spine * .43f) * bind[1];
            bones[2].rotation = chest * bind[2];
            bones[3].rotation = chest * Quaternion.Euler(head * .40f) * bind[3];
            bones[4].rotation = chest * Quaternion.Euler(head) * bind[4];
        }

        public Vector3 At(Vector3 point) => Hip + body * (point * Scale);

        public void Arm(bool left, Vector3 wrist, Vector3 elbow, Vector3 trackedUpper, Vector3 trackedFore, float trackedWeight, float grip, float palm)
        {
            int i = left ? 5 : 8;
            Vector3 animatedGoal = Hip + chest * (wrist * Scale);
            Vector3 pole = chest * elbow;
            var clavicle = shoulders[left ? 0 : 1];
            if (clavicle != null)
            {
                float lift = Mathf.Clamp((wrist.y - .36f) * 17, -3, 11);
                clavicle.rotation = Quaternion.AngleAxis((left ? -1 : 1) * lift, chest * Vector3.forward) * clavicle.rotation;
            }
            if (trackedWeight > .002f)
            {
                float upperLength = (rest[i+1] - rest[i]).magnitude;
                float foreLength = (rest[i+2] - rest[i+1]).magnitude;
                Vector3 upper = chest * trackedUpper.normalized;
                Vector3 lower = chest * trackedFore.normalized;
                animatedGoal = Vector3.Lerp(animatedGoal, Joint(i) + upper * upperLength + lower * foreLength, trackedWeight);
                Vector3 observedBend = Vector3.ProjectOnPlane(upper, (upper * upperLength + lower * foreLength).normalized);
                float confidence = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.10f, .37f, observedBend.magnitude));
                if (confidence > 0)
                    pole = Vector3.Slerp(pole.normalized, observedBend.normalized, trackedWeight * .80f * confidence);
            }
            SolveArm(left, animatedGoal, pole, grip, palm);
        }

        public void Reach(bool left, Vector3 target, float weight, float grip, float palm)
        {
            if (weight <= 0) return;
            Vector3 pole = chest * new Vector3(left ? -1 : 1, -.50f, -.58f);
            int wrist = left ? 7 : 10;
            Vector3 oldAxis = (Joint(wrist) - Joint(wrist-2)).normalized;
            Vector3 oldBend = Vector3.ProjectOnPlane(Joint(wrist-1)-Joint(wrist-2),oldAxis);
            if (oldBend.sqrMagnitude > .00001f)
                pole = Vector3.Slerp(oldBend.normalized,pole.normalized,weight);
            SolveArm(left, Vector3.Lerp(Joint(wrist), target, weight), pole, grip, palm);
        }

        public float KnuckleLength(bool left) => knuckleLength[left ? 0 : 1];

        public Vector3 Knuckle(bool left)
        {
            int wrist = left ? 7 : 10;
            var joint = knuckles[left ? 0 : 1];
            return joint != null ? joint.position : Joint(wrist)+(Joint(wrist)-Joint(wrist-1)).normalized*KnuckleLength(left);
        }

        public void Punch(bool left, Vector3 target, float weight)
        {
            int wrist = left ? 7 : 10;
            Vector3 first = Vector3.Lerp(Knuckle(left),target,weight);
            float roll = left ? -6 : 7;
            Reach(left,first-(Knuckle(left)-Joint(wrist)),1,.96f,roll);
            // Correct the offset after the wrist rotates. Both solves refer to the
            // same preceding frame and share the same anatomical rate limits.
            Reach(left,Joint(wrist)+first-Knuckle(left),1,.96f,roll);
        }

        void SolveArm(bool left, Vector3 target, Vector3 pole, float grip, float palm)
        {
            int i = left ? 5 : 8;
            Solve(i, target, pole, chest, Vector3.back, 9, 142, 57);
            Quaternion fore = bones[i+1].rotation * Quaternion.Inverse(bind[i+1]);
            Vector3 axis = (Joint(i+2)-Joint(i+1)).normalized;
            bones[i+2].rotation = Quaternion.AngleAxis((left ? -1 : 1) * palm, axis) * fore * bind[i+2];
            int first = left ? 0 : 15;
            for (int f = 0; f < 15; f++) fingerShape[first + f] = (f < 3 ? .52f : .88f) * grip;
        }

        public void Fingers() => actor.ApplyFingerCurls(fingerShape);

        public float LegReach(bool left)
        {
            int i = left ? 11 : 15;
            return (rest[i+1]-rest[i]).magnitude + (rest[i+2]-rest[i+1]).magnitude;
        }

        public float AnkleClearance(bool left) => ankleClearance[left ? 0 : 1];
        public float ShoeHeight(bool left) => actor.SoleContact?.SoleHeight(left ? 0 : 1)
            ?? Joint(left ? 13 : 17).y-AnkleClearance(left);

        public void PinSupportingFoot(Vector3 anchor, float weight)
        {
            if (weight <= 0) return;
            Vector3 correction = anchor-Joint(13);
            correction.y = Floor - ShoeHeight(true);
            Move(correction * weight);
        }

        public void Leg(bool left, Vector3 ankle, float grounded, float pitch, float supine,
            Vector3 authoredFoot, float authoredWeight, float authoredPitch)
        {
            int i = left ? 11 : 15;
            Vector3 target = At(ankle);
            float length = (rest[i+1]-rest[i]).magnitude + (rest[i+2]-rest[i+1]).magnitude;
            target = Vector3.Lerp(target,authoredFoot,authoredWeight);
            if (supine > 0)
            {
                Vector3 direction = body * new Vector3(left ? -.20f : .14f,-1,left ? -.025f : .10f).normalized;
                target = Vector3.Lerp(target,Joint(i) + direction * (length * (left ? .986f : .956f)),supine);
            }
            Vector3 pole = body * new Vector3(left ? -.19f : .19f, .06f, 1);
            Solve(i, target, pole, body, Vector3.forward, 5, 145, 32);
            // A halfway quaternion between pelvis and shin has two equally short paths
            // in a vertical kick. Work in the anatomical sagittal plane instead.
            Vector3 shin = Quaternion.Inverse(body) * (Joint(i+2) - Joint(i+1)).normalized;
            float sagittal = Mathf.Asin(Mathf.Clamp(-shin.z, -1, 1)) * Mathf.Rad2Deg;
            float bank = Mathf.Asin(Mathf.Clamp(shin.x, -1, 1)) * Mathf.Rad2Deg * .23f;
            float raised = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.15f, .60f, ankle.y));
            float toe = Mathf.Lerp(.46f * sagittal + pitch, -77f, raised);
            toe = Mathf.Lerp(toe,authoredPitch,authoredWeight);
            Quaternion flight = body * Quaternion.Euler(toe, 0, bank);
            float upright = Vector3.Dot(body * Vector3.up, Vector3.up);
            float plant = grounded * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.18f, .89f, upright));
            Quaternion shoe = Quaternion.Slerp(flight, heading * Quaternion.Euler(pitch * .19f, 0, 0), plant);
            Quaternion shinFrame = bones[i+1].rotation * Quaternion.Inverse(bind[i+1]);
            Quaternion ankleRotation = Quaternion.Inverse(shinFrame) * shoe;
            if (sampleStep > 0)
                ankleRotation = Quaternion.RotateTowards(lastRotations[i+2], ankleRotation, 780f * sampleStep);
            rotations[i+2] = ankleRotation;
            shoe = shinFrame * ankleRotation;
            bones[i+2].rotation = shoe * bind[i+2];
            bones[i+3].rotation = shoe * bind[i+3];
        }

        void Solve(int i, Vector3 target, Vector3 pole, Quaternion basis, Vector3 bindPole,
            float minFlex, float maxFlex, float maxTwist)
        {
            Vector3 upperRest = rest[i+1]-rest[i], lowerRest = rest[i+2]-rest[i+1];
            float a = upperRest.magnitude, b = lowerRest.magnitude;
            Vector3 delta = target - Joint(i);
            if (delta.sqrMagnitude < 1e-7f) delta = basis * upperRest;
            Vector3 axis = delta.normalized;
            if (sampleStep > 0)
                axis = Vector3.RotateTowards(basis * lastAxes[i], axis, 960f * Mathf.Deg2Rad * sampleStep, 0);
            float reach = Mathf.Clamp(delta.magnitude, ReachLength(a,b,maxFlex), ReachLength(a,b,minFlex));
            float flex = Mathf.Acos(Mathf.Clamp((reach*reach-a*a-b*b)/(2*a*b),-1,1)) * Mathf.Rad2Deg;
            if (sampleStep > 0) flex = Mathf.MoveTowards(lastFlexion[i], flex, (i < 11 ? 870f : 995f)*sampleStep);
            flexion[i] = flex;
            reach = ReachLength(a,b,flex);
            Vector3 bend = Vector3.ProjectOnPlane(pole,axis);
            float fallback = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.025f, .26f, bend.magnitude));
            Vector3 outward = i < 11 ? Vector3.down : (i == 11 ? Vector3.left : Vector3.right);
            bend += Vector3.ProjectOnPlane(basis * outward, axis) * (.54f * fallback);
            bend.Normalize();
            if (sampleStep > 0)
            {
                // Parallel transport the elbow/knee around the current shoulder-to-wrist axis.
                // The wrist still meets the target while the bend plane crosses a singular pose.
                Vector3 former = Quaternion.FromToRotation(basis*lastAxes[i],axis) * (basis*lastPoles[i]);
                float turn = Vector3.SignedAngle(former,bend,axis);
                bend = Quaternion.AngleAxis(Mathf.Clamp(turn,-640f*sampleStep,640f*sampleStep),axis) * former;
            }
            Quaternion inverseBasis = Quaternion.Inverse(basis);
            axes[i] = inverseBasis * axis;
            poles[i] = inverseBasis * bend;
            float along = (a*a-b*b+reach*reach)/(2*reach);
            Vector3 elbow = along*axis + bend*Mathf.Sqrt(Mathf.Max(.000001f,a*a-along*along));
            Vector3 plane = Vector3.Cross(axis,bend).normalized;
            Vector3 bindAxis = (upperRest+lowerRest).normalized;
            Vector3 bindBend = Vector3.ProjectOnPlane(upperRest.normalized,bindAxis);
            if(bindBend.sqrMagnitude < .0225f) bindBend = Vector3.ProjectOnPlane(bindPole,bindAxis);
            Vector3 bindPlane = Vector3.Cross(bindAxis,bindBend).normalized;
            Quaternion upper = LimbRotation(i, upperRest, elbow, bindPlane, plane, basis, maxTwist);
            Quaternion lower = LimbRotation(i+1, lowerRest, axis*reach-elbow, bindPlane, plane, upper, maxTwist*.75f);
            bones[i].rotation = upper*bind[i];
            bones[i+1].rotation = lower*bind[i+1];
        }

        static float ReachLength(float a,float b,float flex) =>
            Mathf.Sqrt(a*a + b*b + 2*a*b*Mathf.Cos(flex*Mathf.Deg2Rad));

        Quaternion LimbRotation(int index, Vector3 restDir, Vector3 desired, Vector3 restPlane, Vector3 plane, Quaternion parent, float limit)
        {
            Vector3 axis = desired.normalized;
            Quaternion swing = Quaternion.FromToRotation(parent*restDir, desired) * parent;
            float twist = Vector3.SignedAngle(Vector3.ProjectOnPlane(swing*restPlane,axis),plane,axis);
            Quaternion result = Quaternion.AngleAxis(Mathf.Sin(twist * Mathf.Deg2Rad) * limit, axis) * swing;
            if (sampleStep > 0)
            {
                Quaternion previous = parent * lastRotations[index];
                Quaternion aligned = Quaternion.FromToRotation(previous*restDir,desired) * previous;
                float roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(aligned*restPlane,axis),
                    Vector3.ProjectOnPlane(result*restPlane,axis),axis);
                result = Quaternion.AngleAxis(Mathf.Clamp(roll,-420f*sampleStep,420f*sampleStep),axis) * aligned;
            }
            rotations[index] = Quaternion.Inverse(parent) * result;
            return result;
        }

        public void Move(Vector3 delta) => bones[0].position += delta;

        public void Settle(float weight)
        {
            if (weight <= 0) return;
            float sole = actor.SoleContact?.LowestSole() ?? Mathf.Min(Joint(13).y,Joint(17).y)-.06f*Scale;
            float trunk = Mathf.Min(Joint(0).y-.15f*Scale,Joint(2).y-.13f*Scale);
            float knees = Mathf.Min(Joint(12).y,Joint(16).y)-.065f*Scale;
            float low = Mathf.Min(Mathf.Min(trunk,knees),Mathf.Min(sole,Joint(4).y-.105f*Scale));
            Move(Vector3.up*((Floor-low)*weight));
        }
    }

    sealed class RecordedArmDirections
    {
        readonly float[] data;
        readonly int count, rate;
        public RecordedArmDirections(string id)
        {
            var asset = Resources.Load<TextAsset>("DollFight/UltimateMotion/" + id + "-arms");
            if (asset == null) throw new FileNotFoundException("Missing baked arm directions for " + id);
            using var reader = new BinaryReader(new MemoryStream(asset.bytes));
            count = reader.ReadInt32(); rate = reader.ReadInt32();
            data = new float[count*14];
            for (int i=0;i<data.Length;i++) data[i]=reader.ReadSingle();
        }

        public void Sample(float t, bool left, out Vector3 upper, out Vector3 fore, out float weight)
        {
            float frame=Mathf.Clamp(t*rate,0,count-1);
            int index=Mathf.FloorToInt(frame);
            int a=index*14+(left?0:7), b=Mathf.Min(index+1,count-1)*14+(left?0:7);
            float u=frame-index;
            upper = Vector3.Lerp(Read(a),Read(b),u);
            fore = Vector3.Lerp(Read(a+3),Read(b+3),u);
            weight = Mathf.Lerp(data[a+6],data[b+6],u);
        }
        Vector3 Read(int i) => new Vector3(data[i],data[i+1],data[i+2]);
    }
}
