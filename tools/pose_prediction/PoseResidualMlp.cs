using System;
using System.IO;
using AstraUnity;
using UnityEngine;

/// <summary>Offline inference for the binary weights and feature layout written by evaluate.py.</summary>
public sealed class PoseResidualMlp
{
    const int Frames = 8, Joints = 19, XYZ = Joints * 3, FrameFeatures = XYZ + Joints + 1;
    const int Inputs = Frames * FrameFeatures, Hidden = 16, Outputs = 2 * XYZ;
    readonly float[] w = new float[Inputs * Hidden], b = new float[Hidden];
    readonly float[] v = new float[Hidden * Outputs], c = new float[Outputs];
    readonly float[] x = new float[Inputs], anchor = new float[XYZ], h = new float[Hidden], y = new float[Outputs];

    public PoseResidualMlp(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        long expectedBytes = sizeof(float) * (w.Length + b.Length + v.Length + c.Length);
        if (reader.BaseStream.Length != expectedBytes)
            throw new InvalidDataException($"Expected {expectedBytes} bytes in the residual MLP.");
        foreach (float[] layer in new[] { w, b, v, c })
            for (int i = 0; i < layer.Length; i++)
            {
                layer[i] = reader.ReadSingle();  // BinaryReader reads little-endian IEEE floats.
                if (!float.IsFinite(layer[i])) throw new InvalidDataException("Non-finite MLP weight.");
            }
    }

    /// <summary>Eight chronological SDK samples in mm. Output is pelvis-relative mm in SDK order,
    /// first 19 joints at 2/30 s then 19 at 3/30 s. One instance reuses its inference buffers.</summary>
    public void Predict(SkeletonBody[] history, double[] seconds, Vector3[] future)
    {
        if (history.Length != Frames || seconds.Length != Frames || future.Length != 2 * Joints)
            throw new ArgumentException("Expected 8 body samples, 8 times, and 38 output positions.");
        Array.Clear(anchor, 0, anchor.Length);
        for (int t = 0; t < Frames; t++)
        {
            var body = history[t];
            var root = body?.Joint(JointType.BaseSpine);
            bool rootVisible = Visible(root);
            int offset = t * FrameFeatures;
            for (int j = 0; j < Joints; j++)
            {
                var joint = body?.Joint((JointType)j);
                bool visible = rootVisible && Visible(joint);
                x[offset + XYZ + j] = visible ? 1f : 0f;
                if (!visible) continue;
                var p = (joint.position - root.position) * .001f;
                anchor[3 * j] = p.x;
                anchor[3 * j + 1] = p.y;
                anchor[3 * j + 2] = p.z;
            }
            Array.Copy(anchor, 0, x, offset, XYZ);
            x[offset + FrameFeatures - 1] = (float)(seconds[t] - seconds[Frames - 1]);
        }
        // The first seven rows are offsets from the final carried pose.
        // The eighth retains that pose as the model's absolute morphological reference.
        for (int t = 0; t < Frames - 1; t++)
            for (int k = 0; k < XYZ; k++) x[t * FrameFeatures + k] -= anchor[k];

        Array.Copy(b, h, Hidden);
        for (int i = 0; i < Inputs; i++)
            for (int j = 0; j < Hidden; j++) h[j] += x[i] * w[i * Hidden + j];
        for (int j = 0; j < Hidden; j++) h[j] = (float)Math.Tanh(h[j]);
        Array.Copy(c, y, Outputs);
        for (int i = 0; i < Hidden; i++)
            for (int j = 0; j < Outputs; j++) y[j] += h[i] * v[i * Outputs + j];

        for (int horizon = 0; horizon < 2; horizon++)
        {
            int offset = horizon * XYZ;
            var root = ReadPose(offset, (int)JointType.BaseSpine);
            for (int j = 0; j < Joints; j++)
                future[horizon * Joints + j] = (ReadPose(offset, j) - root) * 1000f;
        }
    }

    static bool Visible(SkeletonJoint joint) => joint != null && joint.status == 2 && float.IsFinite(joint.position.x)
        && float.IsFinite(joint.position.y) && float.IsFinite(joint.position.z);

    Vector3 ReadPose(int offset, int joint)
    {
        int k = 3 * joint;
        return new Vector3(anchor[k] + y[offset + k], anchor[k + 1] + y[offset + k + 1],
            anchor[k + 2] + y[offset + k + 2]);
    }
}
