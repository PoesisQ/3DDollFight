using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AstraUnity;
using UnityEngine;

// Replay consecutive eight-sample windows through the same class as the live receiver.
// Input: window,t, then 19 (status,x,y,z) groups in SDK order, in millimetres.
// Output: window,horizon, then 19 xyz groups in millimetres. No headers.
internal sealed class ScoreKalman
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    readonly AstraPoseEstimator filter;
    readonly PoseResidualMlp model;
    readonly bool integrated;
    readonly SkeletonBody[] history = new SkeletonBody[8];
    readonly double[] times = new double[8];
    readonly Vector3[] future = new Vector3[38];
    bool benchmark;

    ScoreKalman(string modelPath, bool benchmark, bool integrated)
    {
        this.integrated = integrated;
        if (modelPath != null) model = new PoseResidualMlp(modelPath);
        filter = new AstraPoseEstimator(integrated ? model : null);
        this.benchmark = benchmark;
        for (int t = 0; t < history.Length; t++)
        {
            var body = new SkeletonBody { id = 1, status = 2, joints = new SkeletonJoint[19] };
            for (int j = 0; j < 19; j++) body.joints[j] = new SkeletonJoint { type = j };
            history[t] = body;
        }
    }

    static int Main(string[] args)
    {
        if (args.Length < 2 || args.Length > 5)
        {
            Console.Error.WriteLine("Usage: ScoreKalman INPUT.csv OUTPUT.csv [MODEL.bin [--benchmark] [--integrated]]");
            return 2;
        }
        string modelPath = null;
        bool benchmark = false, integrated = false;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--benchmark") benchmark = true;
            else if (args[i] == "--integrated") integrated = true;
            else if (modelPath == null) modelPath = args[i];
            else
            {
                Console.Error.WriteLine("Unexpected argument: " + args[i]);
                return 2;
            }
        }
        if ((benchmark || integrated) && modelPath == null)
        {
            Console.Error.WriteLine("--benchmark and --integrated require MODEL.bin.");
            return 2;
        }
        string output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var scorer = new ScoreKalman(modelPath, benchmark, integrated);
            using (var writer = new StreamWriter(temporary)) scorer.Score(File.ReadLines(args[0]), writer);
            File.Move(temporary, output, true);
            return 0;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    void Score(System.Collections.Generic.IEnumerable<string> rows, StreamWriter writer)
    {
        int window = 0, samples = 0, line = 0;
        double previousTime = double.NegativeInfinity;
        foreach (string row in rows)
        {
            line++;
            string[] values = row.Split(',');
            if (values.Length != 78) throw new InvalidDataException($"Line {line} needs 78 columns.");
            int next = int.Parse(values[0], Invariant);
            if (samples == 0 || next != window)
            {
                if (samples != 0) WriteWindow(writer, window, samples);
                filter.Reset();
                window = next;
                samples = 0;
                previousTime = double.NegativeInfinity;
            }
            double time = double.Parse(values[1], Invariant);
            if (!double.IsFinite(time) || time <= previousTime)
                throw new InvalidDataException($"Invalid sample time at line {line}.");
            previousTime = time;
            if (samples >= history.Length) throw new InvalidDataException($"Window {window} exceeds 8 samples.");
            var body = history[samples];
            times[samples] = time;
            for (int i = 0; i < body.joints.Length; i++)
            {
                var joint = body.joints[i];
                int column = 2 + i * 4;
                float status = float.Parse(values[column], Invariant);
                if (status != 0f && status != 1f && status != 2f)
                    throw new InvalidDataException($"Invalid status at line {line}, joint {i}.");
                joint.status = (int)status;
                if (joint.status == 0) { joint.position = Vector3.zero; continue; }
                joint.position = new Vector3(float.Parse(values[column + 1], Invariant),
                    float.Parse(values[column + 2], Invariant), float.Parse(values[column + 3], Invariant));
            }
            if (model == null || integrated) filter.Observe(body, time);
            samples++;
        }
        if (samples != 0) WriteWindow(writer, window, samples);
    }

    void WriteWindow(StreamWriter writer, int window, int samples)
    {
        if (samples != 8) throw new InvalidDataException($"Window {window} has {samples} samples; expected 8.");
        bool standaloneMlp = model != null && !integrated;
        if (standaloneMlp)
        {
            if (benchmark)
            {
                const int repetitions = 4000;
                for (int i = 0; i < 256; i++) model.Predict(history, times, future);
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < repetitions; i++) model.Predict(history, times, future);
                clock.Stop();
                Console.Error.WriteLine($"C# features and MLP per warm 8-frame window ({repetitions} repetitions): " +
                    (clock.Elapsed.TotalMilliseconds / repetitions).ToString("G5", Invariant) + " ms");
                benchmark = false;
            }
            model.Predict(history, times, future);
        }
        for (int horizon = 2; horizon <= 3; horizon++)
        {
            var prediction = !standaloneMlp ? filter.Sample(horizon / 30.0, false) : null;
            writer.Write(window.ToString(Invariant));
            writer.Write(',');
            writer.Write(horizon.ToString(Invariant));
            for (int i = 0; i < 19; i++)
            {
                var joint = prediction?.joints[i];
                if (!standaloneMlp && (joint == null || joint.status == 0)) { writer.Write(",NaN,NaN,NaN"); continue; }
                Vector3 point = !standaloneMlp ? joint.position : future[(horizon - 2) * 19 + i];
                writer.Write(',');
                writer.Write(point.x.ToString("R", Invariant));
                writer.Write(',');
                writer.Write(point.y.ToString("R", Invariant));
                writer.Write(',');
                writer.Write(point.z.ToString("R", Invariant));
            }
            writer.WriteLine();
        }
    }
}
