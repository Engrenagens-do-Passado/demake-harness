using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using helengine.animation.runtime;
using helengine.skinning.runtime;

namespace helengine.demake.windows;

/// <summary>Reads little-endian IDST v10 bones and sequence descriptors with their embedded or sibling IDSQ channels.</summary>
internal sealed class GoldClipsReader
{
    const int HeaderSize = 244, BoneSize = 112, SequenceSize = 176, GroupSize = 104, ChannelsPerBone = 6;
    const int EventSize = 76, PivotSize = 20, MaxEvents = 65536;
    const int MaxGroupBytes = 64 * 1024 * 1024, MaxInputBytes = 256 * 1024 * 1024;
    const int MaxSamplePairs = 4_000_000;

    internal sealed record Sequence(int Index, string Label, int Group, int Offset, int Frames, float Fps,
        int Blends, GoldClips.BlendAxis[] BlendAxes, int Activity, int Weight, int Flags,
        int MotionFlags, int MotionBone, float[] LinearMovementMetres, GoldClips.SequenceEvent[] Events);
    sealed record Bone(string Path, float[] Rest, float[] Scale);

    readonly Bone[] bones;
    readonly byte[][] groups;
    readonly Dictionary<int,int>[] ends;
    internal GoldClips.Group[] Groups { get; }
    internal GoldClips.Controller[] Controllers { get; }
    internal Sequence[] Sequences { get; }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException("Studio animation: " + message);
    }

    static int I(byte[] data, int p) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p,4));
    static float F(byte[] data, int p)
    {
        float x = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(p,4));
        Check(float.IsFinite(x), "nonfinite value");
        return x;
    }

    static string Text(byte[] data, int at, int capacity)
    {
        ReadOnlySpan<byte> bytes = data.AsSpan(at, capacity);
        int n = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(n < 0 ? bytes : bytes[..n]);
    }

    static void Table(byte[] model, int start, int count, int stride, int max)
    {
        Check(count >= 0 && count <= max && (count == 0 ||
            (start >= HeaderSize && start <= model.Length - count * stride)), "invalid table range");
    }

    internal GoldClipsReader(string file, byte[] model, BindJoint[] joints)
    {
        Check(model.Length >= HeaderSize && model.Length <= MaxInputBytes &&
            model.AsSpan().StartsWith("IDST"u8) && I(model,4)==10 && I(model,72)==model.Length, "expected IDST v10");
        int count = I(model,164), descriptors = I(model,168);
        Table(model, descriptors, count, SequenceSize, 2048);
        if (count == 0)
        {
            bones = []; groups = []; ends = []; Groups = []; Sequences = []; Controllers = [];
            return;
        }

        bones = ReadBones(model, joints);
        Controllers = ReadControllers(model, bones.Length);
        int groupCount = I(model,172), directory = I(model,176);
        Table(model, directory, groupCount, GroupSize, 16);
        Check(groupCount > 0 && directory >= descriptors + count * SequenceSize, "invalid sequence group table");
        int firstAnimationByte = ValidateSkeletonTables(model, descriptors);
        ValidateSequenceTables(model, descriptors, count, directory);
        groups = new byte[groupCount][];
        ends = new Dictionary<int,int>[groupCount];
        Groups = new GoldClips.Group[groupCount];
        int bytesLeft = MaxInputBytes;
        string authored = Text(model,8,64).Replace('\\','/').Split('/')[^1];
        for (int i=0; i<groupCount; i++)
        {
            string name = Path.GetFileName(file);
            byte[] bytes = model;
            if (i != 0)
            {
                string entry = Text(model, directory + i*GroupSize + 32, 64);
                (name, bytes) = ReadGroup(file, i, entry, authored, bytesLeft);
            }
            groups[i] = bytes;
            bytesLeft -= bytes.Length;
            Groups[i] = new(i, name, Text(bytes,8,64).Replace('\\','/').Split('/')[^1],
                Convert.ToHexString(SHA256.HashData(bytes)));
        }

        Sequences = new Sequence[count];
        long samples = 0;
        for (int index=0; index<count; index++)
        {
            var s = Descriptor(model, index, descriptors + SequenceSize*index);
            Sequences[index] = s;
            samples += (long)s.Frames * bones.Length * s.Blends;
            Check(samples <= MaxSamplePairs, "sample budget exceeded");
        }
        for (int g=0; g<groupCount; g++)
        {
            // A truncated channel must not borrow samples from another sequence, a descriptor or a sibling file.
            int limit = g == 0 ? descriptors : groups[g].Length;
            var ordered = Sequences.Where(s=>s.Group==g).OrderByDescending(s=>s.Offset);
            ends[g] = new();
            foreach (var s in ordered)
            {
                Check(s.Offset >= (g == 0 ? firstAnimationByte : 76) && (s.Offset & 1) == 0 &&
                    s.Offset <= limit - 12*bones.Length*s.Blends, $"invalid animation range at sequence {s.Index}");
                ends[g].Add(s.Offset,limit);
                limit = s.Offset;
            }
        }
    }

    // IDST v10 stores event and pivot tables between the descriptor array and the group directory.
    // Validate all extents before allocating or following pointers, including events for external IDSQ clips.
    static void ValidateSequenceTables(byte[] model, int descriptors, int count, int directory)
    {
        int first = descriptors + count * SequenceSize;
        int remaining = MaxEvents;
        var tables = new List<(int Start,int End)>();
        void Add(int start, int rows, int stride)
        {
            if (rows == 0) return;
            Check(rows > 0 && start >= first && (start & 3) == 0 && start <= directory &&
                  rows <= (directory - start) / stride, "invalid sequence event or pivot table");
            tables.Add((start,start + rows*stride));
        }
        for (int i = 0; i < count; i++)
        {
            int p = descriptors + i * SequenceSize;
            int events = I(model,p+48);
            Check(events >= 0 && events <= remaining, "invalid sequence event count");
            remaining -= events;
            Add(I(model,p+52),events,EventSize);
            Add(I(model,p+64),I(model,p+60),PivotSize);
        }
        foreach (var table in tables.OrderBy(t=>t.Start))
        {
            Check(table.Start >= first, "overlapping sequence event or pivot tables");
            first = table.End;
        }
    }

    static GoldClips.SequenceEvent[] ReadEvents(byte[] model, int descriptor, int frames, float fps)
    {
        int count = I(model,descriptor+48), p = I(model,descriptor+52);
        var events = new GoldClips.SequenceEvent[count];
        for (int j = 0; j < count; j++, p += EventSize)
        {
            int frame = I(model,p);
            Check((uint)frame < frames, "event frame outside sequence");
            // A constant one-frame clip may legally have a zero nominal frame rate.
            double seconds = frame == 0 ? 0 : frame/(double)fps;
            events[j] = new(frame,I(model,p+4),I(model,p+8),Text(model,p+12,64),seconds);
        }
        return events;
    }

    // In v10 the base file stores the skeleton, controllers and hitboxes before the local sample streams.
    int ValidateSkeletonTables(byte[] model, int descriptors)
    {
        int boneTable = I(model,144), end = boneTable + bones.Length * BoneSize;
        if (Controllers.Length != 0)
        {
            int controllerTable = I(model,152);
            Check(controllerTable >= end, "overlapping controller table");
            end = controllerTable + Controllers.Length * 24;
        }
        int boxes = I(model,156);
        if (boxes != 0)
        {
            int table = I(model,160);
            Table(model,table,boxes,32,65536);
            Check(table >= end, "overlapping hitbox table");
            end = table + boxes * 32;
        }
        Check(descriptors >= end, "descriptor table overlaps skeleton");
        for (int joint=0; joint<bones.Length; joint++)
            for (int axis=0; axis<ChannelsPerBone; axis++)
            {
                int slot = I(model,boneTable + joint * BoneSize + 40 + axis * 4);
                Check(slot == -1 || ((uint)slot < Controllers.Length && Controllers[slot].Joint == joint &&
                    (Controllers[slot].Type & 63) == 1<<axis), "invalid controller binding");
            }
        return end;
    }

    static Bone[] ReadBones(byte[] model, BindJoint[] joints)
    {
        int count = I(model,140), table = I(model,144);
        Table(model, table, count, BoneSize, 128);
        Check(count > 0 && count == joints.Length, "skeleton size mismatch");
        var result = new Bone[count];
        for (int i=0; i<count; i++)
        {
            int p = table + i*BoneSize;
            int parent = I(model,p+32);
            Check(parent >= -1 && parent < i && parent == joints[i].Parent, "skeleton parent mismatch");
            string name = GoldStudioSpace.JointSegment(Text(model,p,32),i);
            string path = parent < 0 ? name : joints[parent].Path + "/" + name;
            Check(name.Length>0 && path == joints[i].Path, "skeleton path mismatch");
            float[] rest = new float[6], scale = new float[6];
            for (int j=0; j<6; j++)
            {
                rest[j] = F(model,p+64+j*4);
                scale[j] = F(model,p+88+j*4);
            }
            result[i] = new(path,rest,scale);
        }
        return result;
    }

    static GoldClips.Controller[] ReadControllers(byte[] model, int boneCount)
    {
        int count = I(model,148), table = I(model,152);
        Table(model, table, count, 24, 256);
        var controllers = new GoldClips.Controller[count];
        for (int i=0; i<count; i++)
        {
            int p = table + i*24;
            int joint = I(model,p);
            Check((uint)joint < boneCount, "invalid controller joint");
            controllers[i] = new(joint,I(model,p+4),F(model,p+8),F(model,p+12),I(model,p+16),I(model,p+20));
        }
        return controllers;
    }

    static (string Name, byte[] Bytes) ReadGroup(string file, int index, string label, string authored, int remaining)
    {
        // Derive the sibling from the supplied file. A models\... label is evidence, never a path to resolve.
        string suffix = index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + ".mdl";
        string name = Path.GetFileNameWithoutExtension(file) + suffix;
        string[] parts = label.Replace('\\','/').Split('/');
        Check(parts.All(x=>x is not ("" or "." or "..") && !x.Contains(':')) &&
            parts[^1].Equals(name, StringComparison.OrdinalIgnoreCase), "unexpected sequence group name");
        string dir = Path.GetDirectoryName(file)!;
        var matches = Directory.EnumerateFiles(dir).Where(f=>Path.GetFileName(f).Equals(name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        Check(matches.Length==1 && (File.GetAttributes(matches[0]) & FileAttributes.ReparsePoint)==0,
            $"missing, indirect or ambiguous sequence group {name}");
        using var source = File.OpenRead(matches[0]);
        Check(source.Length>=76 && source.Length<=Math.Min(MaxGroupBytes,remaining), "invalid sequence group size");
        byte[] data = new byte[(int)source.Length];
        source.ReadExactly(data);
        // A renamed distribution may retain both original header names. Only the descriptor's sibling was opened.
        string header = Text(data,8,64).Replace('\\','/');
        string normalized = label.Replace('\\','/');
        string original = normalized[..(normalized.Length-name.Length)] + Path.GetFileNameWithoutExtension(authored) + suffix;
        bool sameAuthor = authored.EndsWith(".mdl",StringComparison.OrdinalIgnoreCase) &&
            header.Equals(original,StringComparison.OrdinalIgnoreCase);
        Check(data.AsSpan().StartsWith("IDSQ"u8) && I(data,4)==10 && I(data,72)==data.Length &&
            (header.Equals(normalized,StringComparison.OrdinalIgnoreCase) || sameAuthor),
            "invalid IDSQ signature, revision, length or label");
        return (Path.GetFileName(matches[0]),data);
    }

    Sequence Descriptor(byte[] model, int index, int p)
    {
        string label = Text(model,p,32);
        int activity = I(model,p+40), weight = I(model,p+44);
        Check(weight >= 0, $"negative activity weight at sequence {index}");
        int frames = I(model,p+56), blends = I(model,p+120), group = I(model,p+156), motion = I(model,p+72);
        float fps = F(model,p+32);
        Check(label.Length>0 && frames is >0 and <=65536 && (fps>0 || (fps==0 && frames==1)) && blends is 1 or 2 or 4 &&
            (uint)group < groups.Length && (uint)motion < bones.Length, $"invalid descriptor {index}");
        var movement = GoldStudioSpace.Position(F(model,p+76),F(model,p+80),F(model,p+84));
        var axes = new GoldClips.BlendAxis[blends==4 ? 2 : blends==2 ? 1 : 0];
        for (int j=0; j<axes.Length; j++)
            axes[j] = new(I(model,p+128+j*4),F(model,p+136+j*4),F(model,p+144+j*4));
        return new(index,label,group,I(model,p+124),frames,fps,blends,axes,activity,weight,
            I(model,p+36),I(model,p+68),motion,[(float)movement.X,(float)movement.Y,(float)movement.Z],
            ReadEvents(model,p,frames,fps));
    }

    /// <summary>Builds parent-relative pose keys. Linear locomotion stays separate from in-place bone samples.</summary>
    internal HierarchyAnimationClipAsset Sample(Sequence s, int blend)
    {
        byte[] data = groups[s.Group];
        int end = ends[s.Group][s.Offset];
        int boneChannels = bones.Length * ChannelsPerBone;
        int channelCount = boneChannels * s.Blends;
        int firstData = s.Offset + channelCount*2;
        var starts = new int[channelCount];
        var unique = new SortedSet<int> { end };
        for (int i=0; i<starts.Length; i++)
        {
            int relative = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(s.Offset + i*2,2));
            if (relative == 0) continue;
            int start = s.Offset + i/ChannelsPerBone*12 + relative;
            Check(start >= firstData && start <= end-4 && (start & 1)==0, $"channel offset at sequence {s.Index}");
            starts[i] = start;
            unique.Add(start);
        }
        var limits = new Dictionary<int,int>();
        int upper = end;
        foreach (int start in unique.Reverse())
        {
            limits[start] = upper;
            upper = start;
        }
        var tracks = new HierarchyAnimationTrack[bones.Length];
        var values = new float[ChannelsPerBone][];
        for (int c=0; c<ChannelsPerBone; c++) values[c] = new float[s.Frames];
        for (int joint=0; joint<bones.Length; joint++)
        {
            var bone = bones[joint];
            for (int c=0; c<ChannelsPerBone; c++)
            {
                int start = starts[blend*boneChannels + joint*ChannelsPerBone + c];
                if (start == 0) Array.Fill(values[c],bone.Rest[c]);
                else Decode(data,start,limits[start],bone.Rest[c],bone.Scale[c],values[c]);
                if (joint==s.MotionBone && c<3 && (s.MotionFlags & (1<<c)) != 0) Array.Clear(values[c]);
            }
            var positions = new float3[s.Frames];
            var rotations = new float4[s.Frames];
            for (int frame=0; frame<s.Frames; frame++)
            {
                positions[frame] = GoldStudioSpace.Position(values[0][frame],values[1][frame],values[2][frame]);
                rotations[frame] = GoldStudioSpace.Rotation(values[3][frame],values[4][frame],values[5][frame]);
            }
            // Keep one constant key, so a clip switch also resets the axes this sequence leaves at rest.
            if (positions.All(p=>p.Equals(positions[0]))) positions = [positions[0]];
            if (rotations.All(q=>q.Equals(rotations[0]))) rotations = [rotations[0]];
            tracks[joint] = new()
            {
                TargetPath=bone.Path,
                PositionTimes=Times(positions.Length,s.Fps), PositionValues=positions,
                RotationTimes=Times(rotations.Length,s.Fps), RotationValues=rotations
            };
        }
        return new() { Duration=s.Frames==1 ? 0 : (s.Frames-1)/(double)s.Fps, Tracks=tracks };
    }

    static double[] Times(int frames, float fps)
    {
        var times = new double[frames];
        for (int i=1; i<times.Length; i++) times[i] = i/(double)fps;
        return times;
    }

    // Each pair (valid,total) covers total frames with valid signed 16-bit values, then holds the last one.
    static void Decode(byte[] data, int at, int end, float rest, float scale, float[] result)
    {
        int written = 0;
        while (written < result.Length)
        {
            Check(at <= end-2, "truncated run header");
            int valid = data[at], total = data[at+1];
            at += 2;
            Check(valid>0 && valid<=total && total<=result.Length-written && at<=end-valid*2, "invalid sample run");
            for (int i=0; i<valid; i++)
            {
                float value = rest + scale*BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(at,2));
                Check(float.IsFinite(value), "sample overflow");
                result[written+i] = value;
                at += 2;
            }
            Array.Fill(result,result[written+valid-1],written+valid,total-valid);
            written += total;
        }
    }
}
