using UnityEngine;

namespace DollFight
{
    // Display-only estimate, in the moving shoulder frame. The recognizer
    // always consumes observations on the sensor clock, never this prediction.
    public sealed class LiveAimTarget
    {
        Vector3 previous, position, derivative, velocity;
        public bool Ready { get; private set; }
        public void Reset() => Ready = false;

        public void Observe(Vector3 point, float dt)
        {
            if (!Ready || dt > .15f)
            {
                previous = position = point;
                derivative = velocity = Vector3.zero;
                Ready = true;
                return;
            }
            dt = Mathf.Max(.008f, dt);
            Vector3 difference = Vector3.ClampMagnitude((point - previous) / dt, 5.5f);
            derivative = Vector3.Lerp(derivative, difference, 1 - Mathf.Exp(-11f * dt));
            float rate = 5.5f + 48f * Mathf.Min(1.4f, derivative.magnitude);
            Vector3 next = Vector3.Lerp(position, point, 1 - Mathf.Exp(-rate * dt));
            velocity = Vector3.Lerp(velocity, (next - position) / dt, 1 - Mathf.Exp(-18f * dt));
            previous = point;
            position = next;
        }

        public Vector3 Sample(float age)
        {
            float horizon = Mathf.Clamp(age, 0, .030f);
            return position + Vector3.ClampMagnitude(velocity * horizon, .024f);
        }
    }

    // Hermite decay of the difference between the new target and the last
    // displayed shoulder-relative hand. At the far end both corrections vanish.
    public sealed class LiveHandJoin
    {
        Vector3 last, velocity, offset, velocityOffset, outgoing;
        int layer;
        float began, length, recorded = -100;
        bool firstDerivative;
        public void Reset() { recorded = -100; length = 0; layer = 0; }
        public void Record(Vector3 displayed, float now)
        {
            float dt = now-recorded;
            if (dt < .001f) return;
            velocity = dt < .08f ? Vector3.ClampMagnitude((displayed-last)/dt, 4.5f) : Vector3.zero;
            last = displayed;
            recorded = now;
        }

        public Vector3 Apply(Vector3 target, int nextLayer, float now)
        {
            if (layer != nextLayer)
            {
                layer = nextLayer;
                length = now-recorded <= .09f ? (layer == 0 ? .14f : .105f) : 0;
                offset = last - target;
                velocityOffset = outgoing = velocity;
                began = now;
                firstDerivative = true;
            }
            float age = now-began;
            if (age >= length) return target;
            if (firstDerivative && age > .001f)
            {
                Vector3 targetAtStart = lastTarget;
                velocityOffset = Vector3.ClampMagnitude(outgoing-(target-targetAtStart)/age, 5f);
                firstDerivative = false;
            }
            if (age <= .001f) lastTarget = target;
            float t = age/length, remain = 1-t;
            return target + remain*remain*((1+2*t)*offset + age*velocityOffset);
        }
        Vector3 lastTarget;
    }

    // Short relative-wrist trajectories can start directly out of the preceding
    // recovery. A stationary guard, one bad depth packet or a whole-body step
    // contributes no outward travel.
    public sealed class LivePunchStroke
    {
        readonly Vector3[] history = new Vector3[20];
        readonly float[] time = new float[20];
        int count, head, votes;
        float clock, lost, guardTime;
        LiveMove lastVote;
        Vector3 lastPoint, velocity, firedAt, axis;
        bool latched, inStance;
        public float Speed => velocity.magnitude;
        public bool Available => !latched;

        public void Reset()
        {
            head = count = votes = 0;
            clock = lost = guardTime = 0;
            velocity = Vector3.zero;
            latched = inStance = false;
            lastVote = LiveMove.None;
        }

        public void Consume(Vector3 current, LiveMove move)
        {
            firedAt = current;
            axis = move == LiveMove.Hook ? Vector3.left : Vector3.forward;
            latched = true;
            votes = 0;
        }

        public LiveMove Observe(Vector3 wrist, bool observed, float dt, float elbowReach)
        {
            clock += dt;
            if (!observed)
            {
                lost += dt;
                votes = 0;
                if (lost > .16f) Reset();
                return LiveMove.None;
            }
            float interval = Mathf.Max(.010f, dt + lost);
            if (count > 0)
                velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude((wrist-lastPoint)/interval, 13f),
                    1 - Mathf.Exp(-32f * interval));
            lastPoint = wrist;
            lost = 0;
            bool inGuard = wrist.z > .10f && wrist.magnitude < .86f && Mathf.Abs(wrist.x) < .60f &&
                wrist.y is > -.67f and < .43f && (elbowReach < 0 || elbowReach < .93f);
            if (!inStance)
            {
                guardTime = inGuard ? guardTime+dt : 0;
                if (guardTime < .07f) { count = votes = 0; return LiveMove.None; }
                inStance = true;
            }
            if (latched)
            {
                float travel = Vector3.Dot(wrist-firedAt, axis);
                if (travel > 0) firedAt = wrist;
                if (travel < -.12f) latched = false;
            }

            LiveMove choice = LiveMove.None;
            float best = 0;
            if (!latched && wrist.y is > -.70f and < .55f && wrist.z > .11f)
            {
                for (int j = 1; j <= count; j++)
                {
                    int index = (head - j + history.Length) % history.Length;
                    float age = clock - time[index];
                    if (age > .25f) break;
                    if (age < .055f) continue;
                    Vector3 start = history[index], d = wrist - start;
                    if (start.y < -.72f || start.y > .52f || start.z < -.22f) continue;
                    bool forward = d.z > .145f && wrist.z > .37f && d.z > .70f*Mathf.Abs(d.y) &&
                        d.z > .55f*Mathf.Abs(d.x) && velocity.z > .75f &&
                        wrist.magnitude - start.magnitude > .085f && wrist.magnitude > .61f &&
                        (elbowReach < 0 || elbowReach > .63f);
                    bool sweep = -d.x > .25f && start.x > .10f && wrist.z > .17f &&
                        -velocity.x > 1.05f && -d.x > Mathf.Abs(d.y)*1.15f &&
                        start.z > .08f && (elbowReach < 0 || elbowReach < .96f);
                    float score = forward || sweep ? Mathf.Max(forward ? d.z : 0, sweep ? -d.x : 0) / age : 0;
                    if (score <= best) continue;
                    best = score;
                    choice = sweep && (!forward || -d.x > d.z * 1.15f) ? LiveMove.Hook : LiveMove.Straight;
                }
            }
            history[head] = wrist;
            time[head] = clock;
            head = (head + 1) % history.Length;
            count = Mathf.Min(history.Length, count + 1);
            votes = choice != LiveMove.None && choice == lastVote ? votes + 1 : choice == LiveMove.None ? 0 : 1;
            lastVote = choice;
            return votes >= 2 ? choice : LiveMove.None;
        }
    }

    // A recently seen open palm vetoes that hand's punch. Once it disappears,
    // the shoulder/elbow/wrist trajectory can again supply independent evidence.
    public sealed class LivePalmEvidence
    {
        float lastObserved = float.NegativeInfinity;
        bool open;

        public void Reset() { lastObserved = float.NegativeInfinity; open = false; }
        public bool OpenAt(float now) => open && now - lastObserved <= .24f;
        public void Observe(float grip, float observedAt)
        {
            if (!float.IsFinite(grip) || grip < 0 || grip > 1 || observedAt <= lastObserved) return;
            open = grip <= .35f || (OpenAt(observedAt) && grip <= .48f);
            lastObserved = observedAt;
        }
    }

    // RGB torso twist and elbow travel corroborate a sweeping arm when a
    // camera-facing fist obscures its own wrist. Each exposure contributes once.
    public sealed class LiveOpticalPunch
    {
        long last = -1, wideAt, firedAt, revealAt, lowSample, lowSwing;
        int samples, revealVotes;
        float outer, elbowStart, turnStart;
        float revealWrist, revealElbow, revealTurn;
        readonly Vector3[] window = new Vector3[5];
        readonly long[] stamps = new long[5];
        public bool Corroborates { get; private set; } = true;
        public bool RisingFromRest => last >= 0 && last - lowSwing < 500;
        public void Reset()
        {
            last = -1; wideAt = firedAt = revealAt = lowSample = lowSwing = -10000;
            samples = revealVotes = 0; Corroborates = true;
        }

        public LiveMove Observe(Vector3 wrist, Vector3 elbow, float turn, float confidence, long stamp,
            float elbowConfidence = 1)
        {
            if (stamp == last) return LiveMove.None;
            if (last < 0 || stamp <= last || stamp-last > 200) Reset();
            last = stamp;
            if (confidence >= .70f && elbowConfidence >= .60f)
            {
                // A low hanging arm sweeping back up across the body can look like
                // a hook, especially in the weight transfer preceding a leg lift.
                if (wrist.y < -.70f && wrist.magnitude > .82f)
                {
                    if (stamp - lowSample <= 170) lowSwing = stamp;
                    lowSample = stamp;
                }
                else if (wrist.magnitude < .69f && wrist.y > -.56f && wrist.z > .04f)
                    lowSample = lowSwing = -10000;
            }
            // After a turn uncovers an arm, its earliest elbow is uncertain.
            // Retain that exposure as a candidate. Two further exposures must
            // agree on travel, with a visible finishing elbow and shoulder turn.
            if (stamp-revealAt is >= 45 and <= 290 && turn-revealTurn > .13f &&
                revealWrist-wrist.x > .21f && wrist.z > .16f)
            {
                revealVotes++;
                if (revealVotes >= 2 && stamp-firedAt > 350 && turn-revealTurn > .53f &&
                    revealWrist-wrist.x > .61f && revealElbow-elbow.x > .27f &&
                    confidence >= .50f && elbowConfidence >= .49f)
                {
                    firedAt = stamp; revealAt = wideAt = -10000; Corroborates = true;
                    return LiveMove.Hook;
                }
            }
            if (elbowConfidence is >= .36f and < .62f && confidence is >= .39f and < .75f &&
                wrist.x > .24f && wrist.z > .42f && wrist.y is > -.40f and < .49f &&
                elbow.x > .14f && Mathf.Abs(turn) < .58f &&
                (stamp-revealAt > 290 || wrist.x > revealWrist))
            {
                revealWrist = wrist.x; revealElbow = elbow.x; revealTurn = turn;
                revealAt = stamp; revealVotes = 0;
            }
            if (elbowConfidence < .56f) { Corroborates = true; return LiveMove.None; }
            float advance = 0, sweep = 0, growth = 0;
            bool history = false;
            for (int i = 0; i < Mathf.Min(samples,window.Length); i++)
            {
                long age = stamp-stamps[i];
                if (age < 45 || age > 210) continue;
                history = true;
                advance = Mathf.Max(advance,wrist.z-window[i].z);
                sweep = Mathf.Max(sweep,window[i].x-wrist.x);
                growth = Mathf.Max(growth,wrist.magnitude-window[i].magnitude);
            }
            int slot = samples++ % window.Length;
            stamps[slot] = stamp;
            window[slot] = wrist;
            Corroborates = !history || confidence < .74f || advance > .09f || sweep > .16f || growth > .11f;
            bool turned = turn-turnStart > .19f;
            bool elbowMoved = elbowStart-elbow.x > .105f;
            if (stamp-wideAt is >= 52 and <= 410 && stamp-firedAt > 350 &&
                outer-wrist.x > .40f && wrist.z > .22f && wrist.y is > -.62f and < .55f &&
                turned && elbowMoved)
            {
                firedAt = stamp; wideAt = -10000;
                return LiveMove.Hook;
            }
            if (wrist.x > .24f && wrist.z < .49f && elbow.x > .13f && wrist.y < .54f &&
                (stamp-wideAt > 410 || wrist.x >= outer-.04f))
            {
                outer = wrist.x; turnStart = turn; elbowStart = elbow.x; wideAt = stamp;
            }
            return LiveMove.None;
        }
    }

    // Compare net travel with path length on the sensor clock. Rectifying a
    // noisy velocity before filtering turns alternating noise into forward speed.
    public sealed class LiveFootTravel
    {
        readonly Vector3[] samples = new Vector3[8];
        readonly float[] stamps = new float[8];
        int count, index;
        float time, quiet;
        Vector3 patch;
        public float Speed { get; private set; }
        public bool Still => quiet >= .14f;
        public void Reset() { count = index = 0; Speed = time = quiet = 0; }

        public void Observe(Vector3 point, float dt)
        {
            time += dt;
            point.y = 0;
            Vector3 last = point, sum = point;
            int sampleCount = 1;
            float distance = 0, age = 0;
            for (int j=1;j<=count;j++)
            {
                int i = (index-j+samples.Length)%samples.Length;
                age = time-stamps[i];
                distance += Vector3.Distance(samples[i],last);
                last = samples[i];
                sum += last;
                sampleCount++;
                if (age >= .13f) break;
            }
            float net = Vector3.Distance(point,last);
            if (age >= .06f)
            {
                float coherence = net / Mathf.Max(.001f,distance);
                float speed = Mathf.Min(3f,net/age) * Mathf.InverseLerp(.35f,.80f,coherence);
                Speed = Mathf.Lerp(Speed,speed,1-Mathf.Exp(-25*dt));
                Vector3 center = sum/sampleCount;
                if (Vector3.Distance(center,patch) > .033f || (speed > .34f && net > .047f))
                { patch = center; quiet = 0; }
                else quiet += dt;
            }
            else patch = sum/sampleCount;
            samples[index] = point; stamps[index] = time;
            index = (index+1)%samples.Length; count = Mathf.Min(count+1,samples.Length);
        }
    }

    // World-space shoe anchor and a finite swing. The landing prediction may
    // follow the source early in a step; it stops chasing ankle noise before contact.
    public sealed class LiveGaitStep
    {
        Vector3 from, to, target, heel, velocity;
        float elapsed, duration, travelTime, height, fallSpeed;
        int motion;
        bool ready, followsMeasurement;
        public bool Swinging { get; private set; }
        public float Contact { get; private set; }
        public Vector3 Position { get; private set; }
        public bool CanSupport => Contact > .72f && (!Swinging || elapsed > duration*.65f);

        public void Reset(Vector3 foot, float ground)
        {
            ready = true;
            Swinging = followsMeasurement = false;
            heel = target = foot;
            heel.y = target.y = ground;
            Position = foot;
            velocity = Vector3.zero;
            height = Mathf.Clamp(foot.y-ground, 0, .7f);
            Contact = height < .02f ? 1 : 0;
            elapsed = travelTime = fallSpeed = 0;
        }

        public Vector3 Step(Vector3 desired, float ground, Vector3 forward, float leg,
            bool mayRelease, bool stationarySole, float dt, float sourceSpeed = -1, float measuredClearance = 0)
        {
            if (!ready) Reset(desired, ground);
            desired.y = ground;
            Vector3 old = target;
            float moving = stationarySole ? 0 : Mathf.InverseLerp(.16f,.55f,sourceSpeed);
            target = Vector3.Lerp(target, desired, 1 - Mathf.Exp(-Mathf.Lerp(17,48,moving)*dt));
            if (dt > .0001f)
                velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude((target-old)/dt, 2.1f),
                    1 - Mathf.Exp(-Mathf.Lerp(9,22,moving)*dt));
            Vector3 delta = target - heel;
            float distance = delta.magnitude;
            float threshold = leg * Mathf.Lerp(.12f,.045f,moving);
            if (!Swinging)
            {
                travelTime = mayRelease && !stationarySole && distance > threshold ? travelTime+dt : 0;
                if (travelTime >= Mathf.Lerp(.055f,.019f,moving))
                {
                    from = heel;
                    to = heel + Vector3.ClampMagnitude(delta + velocity*.085f, leg*.64f);
                    float stride = Vector3.Distance(from, to);
                    motion = LiveActionPlayer.GaitDirection(to-from, forward);
                    duration = Mathf.Clamp(.18f + .46f*stride/leg - .045f*velocity.magnitude, .19f, .59f);
                    Swinging = true;
                    followsMeasurement = moving > .3f;
                    elapsed = travelTime = 0;
                }
            }
            measuredClearance = Mathf.Clamp(measuredClearance, 0, leg * .85f);
            if (measuredClearance > height)
            {
                height = Mathf.MoveTowards(height, measuredClearance, dt * 2.8f);
                fallSpeed = 0;
            }
            else if (height > 0)
            {
                fallSpeed += 9.81f * dt;
                height = Mathf.Max(measuredClearance, height - fallSpeed * dt);
            }
            Vector3 foot = heel;
            float support = 1;
            if (Swinging)
            {
                elapsed += dt;
                float phase = Mathf.Clamp01(elapsed/duration);
                if (followsMeasurement)
                {
                    // The visible ankle already has a swing speed curve. Preserve
                    // its horizontal timing and borrow only the measured clearance.
                    Vector3 lead = Vector3.ClampMagnitude(velocity*(moving*.055f),.055f);
                    to = target + lead;
                    if (moving > .45f && elapsed < .64f) phase = Mathf.Min(phase,.86f);
                }
                else if (phase < .62f)
                {
                    Vector3 land = from + Vector3.ClampMagnitude(target + velocity*.055f - from, leg*.64f);
                    to = Vector3.MoveTowards(to, land, dt*.94f*(1-phase/.62f));
                }
                var curve = LiveActionPlayer.GaitSample(motion, phase);
                foot = Vector3.LerpUnclamped(from,to,curve.x);
                if (followsMeasurement)
                    foot = Vector3.Lerp(foot,to,Mathf.SmoothStep(0,1,elapsed/.060f));
                foot.y = ground + curve.y * Vector3.Distance(from,to);
                support = 1 - Mathf.SmoothStep(0,1,Mathf.Min(phase/.16f,(1-phase)/.18f));
                if (phase >= 1) { heel = to; Swinging = false; }
            }
            foot.y = Mathf.Max(foot.y, ground + height);
            Contact = support * (1-Mathf.InverseLerp(.005f,.04f,height));
            return Position = foot;
        }
    }
}
