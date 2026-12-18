using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;
using ZXing.Common;
using ZXing.Common.ReedSolomon;
using CvPoint = OpenCvSharp.Point;
using CvRect = OpenCvSharp.Rect;
using CvSize = OpenCvSharp.Size;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SkrinshoterClone.Services;

public enum EditableObjectKind
{
    Line = 0,
    Arrow = 1,
    Rectangle = 2,
    Ellipse = 3,
    Text = 4,
    Number = 5
}

public sealed class EditableObjectData
{
    public EditableObjectKind Kind { get; set; }
    public WpfColor Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 2;
    public double ArrowSize { get; set; } = 1;
    public double FontSize { get; set; } = 32;
    public WpfPoint Start { get; set; }
    public WpfPoint End { get; set; }
    public WpfRect Bounds { get; set; }
    public string Text { get; set; } = string.Empty;
}

public sealed class EditableFrameVisual
{
    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int ModuleSize { get; init; }
    public WpfRect InnerBounds { get; init; }
    public IReadOnlyList<WpfRect> WhiteStrips { get; init; } = Array.Empty<WpfRect>();
    public IReadOnlyList<WpfRect> BlackRects { get; init; } = Array.Empty<WpfRect>();
}

public sealed class EditableDecodeResult
{
    public BitmapSource BaseImage { get; init; } = null!;
    public IReadOnlyList<EditableObjectData> Objects { get; init; } = Array.Empty<EditableObjectData>();
    public int FrameCount { get; init; }
}

/// <summary>
/// Кодирует элементы аннотаций в полосатую рамку вокруг объекта и декодирует
/// такие рамки из пикселей изображения (в т.ч. после масштабирования и JPEG).
/// </summary>
public static class EditableFrameCodec
{
    public const int ModuleSize = 3;
    public const int RingModules = 6;
    public const int FinderModules = 4;
    private const int DataRows = RingModules - 2; // 4
    private const int CornerBlock = RingModules; // 6
    private const int ParityBytes = 16;
    private const int MaxFrameModules = 2000;
    private const int MaxCapacityBytes = 32768;
    private const int MinDataSideModules = 4;
    private const byte FormatVersion = 1;

    private static readonly ReedSolomonEncoder RsEncoder = new(GenericGF.QR_CODE_FIELD_256);
    private static readonly ReedSolomonDecoder RsDecoder = new(GenericGF.QR_CODE_FIELD_256);

    private static readonly uint[] CrcTable = BuildCrcTable();

    public static bool IsCoreKind(EditableObjectKind kind) =>
        kind is EditableObjectKind.Line or EditableObjectKind.Arrow or EditableObjectKind.Rectangle
            or EditableObjectKind.Ellipse or EditableObjectKind.Text or EditableObjectKind.Number;

    public static IReadOnlyList<EditableFrameVisual> BuildFrames(IEnumerable<EditableObjectData> objects)
    {
        var frames = new List<EditableFrameVisual>();
        foreach (var data in objects)
        {
            var frame = BuildFrame(data);
            if (frame != null)
                frames.Add(frame);
        }

        return frames;
    }

    public static void DrawFrames(DrawingContext dc, IEnumerable<EditableFrameVisual> frames)
    {
        foreach (var frame in frames)
        {
            foreach (var strip in frame.WhiteStrips)
                dc.DrawRectangle(Brushes.White, null, strip);
            foreach (var rect in frame.BlackRects)
                dc.DrawRectangle(Brushes.Black, null, rect);
        }
    }

    public static EditableFrameVisual? BuildFrame(EditableObjectData data)
    {
        if (!IsCoreKind(data.Kind))
            return null;

        var bbox = data.Bounds;
        if (bbox.IsEmpty || bbox.Width < 0.5 || bbox.Height < 0.5)
            return null;
        if (double.IsNaN(bbox.X) || double.IsNaN(bbox.Y) || double.IsNaN(bbox.Width) ||
            double.IsNaN(bbox.Height) || double.IsInfinity(bbox.Width) || double.IsInfinity(bbox.Height))
            return null;

        var text = data.Text ?? string.Empty;
        byte[] extra = data.Kind is EditableObjectKind.Text or EditableObjectKind.Number
            ? BuildTextExtra(text)
            : Array.Empty<byte>();
        var payloadLength = 18 + extra.Length + 4;

        var s = ModuleSize;
        var minW = Math.Max(CornerBlock * 2 + MinDataSideModules,
            (int)Math.Ceiling((bbox.Width + 2.0 * CornerBlock * s) / s));
        var minH = Math.Max(CornerBlock * 2 + MinDataSideModules,
            (int)Math.Ceiling((bbox.Height + 2.0 * CornerBlock * s) / s));

        var w = minW;
        var h = minH;
        List<int> blocks;

        while (true)
        {
            if (w > MaxFrameModules || h > MaxFrameModules)
                return null;

            var cells = DataCellCount(w, h);
            var capacity = cells / 8;
            if (capacity > MaxCapacityBytes)
                return null;

            blocks = ComputeBlocks(capacity, ParityBytes);
            if (blocks.Count > 0)
            {
                var dataCapacity = blocks.Sum(len => len - ParityBytes);
                if (dataCapacity >= payloadLength)
                    break;
            }

            w++;
            h++;
        }

        var dataCapacityTotal = blocks.Sum(len => len - ParityBytes);
        var outerW = w * s;
        var outerH = h * s;
        var centerX = bbox.X + bbox.Width / 2.0;
        var centerY = bbox.Y + bbox.Height / 2.0;
        var left = (int)Math.Round(centerX - outerW / 2.0);
        var top = (int)Math.Round(centerY - outerH / 2.0);
        var inner = new WpfRect(left + CornerBlock * s, top + CornerBlock * s,
            (w - 2 * CornerBlock) * s, (h - 2 * CornerBlock) * s);

        var payload = BuildPayload(data, extra, inner);
        if (payload == null || payload.Length > dataCapacityTotal)
            return null;

        var dataBuffer = new byte[dataCapacityTotal];
        Array.Copy(payload, dataBuffer, payload.Length);

        var bitBytes = EncodeCodeword(dataBuffer, blocks);
        var cellsList = EnumerateDataCells(w, h).ToList();
        var blackCells = new HashSet<(int C, int R)>();

        for (var i = 0; i < cellsList.Count; i++)
        {
            var byteIndex = i / 8;
            var bitIndex = 7 - (i % 8);
            if (byteIndex < bitBytes.Length && ((bitBytes[byteIndex] >> bitIndex) & 1) != 0)
                blackCells.Add(cellsList[i]);
        }

        AddFinderCells(blackCells, w, h, 0, 0);
        AddFinderCells(blackCells, w, h, w - CornerBlock, 0);
        AddFinderCells(blackCells, w, h, 0, h - CornerBlock);
        AddFinderCells(blackCells, w, h, w - CornerBlock, h - CornerBlock);

        var blackRects = blackCells
            .Select(cell => new WpfRect(left + cell.C * s, top + cell.R * s, s, s))
            .ToList();

        var ringThickness = CornerBlock * s;
        var whiteStrips = new List<WpfRect>
        {
            new(left, top, outerW, ringThickness),
            new(left, top + outerH - ringThickness, outerW, ringThickness),
            new(left, top + ringThickness, ringThickness, outerH - 2 * ringThickness),
            new(left + outerW - ringThickness, top + ringThickness, ringThickness, outerH - 2 * ringThickness)
        };

        return new EditableFrameVisual
        {
            Left = left,
            Top = top,
            Width = outerW,
            Height = outerH,
            ModuleSize = s,
            InnerBounds = inner,
            WhiteStrips = whiteStrips,
            BlackRects = blackRects
        };
    }

    private static byte[]? BuildPayload(EditableObjectData data, byte[] extra, WpfRect inner)
    {
        var payload = new List<byte>(64);
        payload.Add((byte)'S');
        payload.Add((byte)'K');
        payload.Add(FormatVersion);
        payload.Add((byte)data.Kind);
        payload.Add(data.Color.R);
        payload.Add(data.Color.G);
        payload.Add(data.Color.B);
        payload.Add(ClampByte(data.Thickness));
        payload.Add(ClampByte(data.ArrowSize * 100.0));
        payload.Add(ClampByte(data.FontSize));

        if (data.Kind is EditableObjectKind.Line or EditableObjectKind.Arrow)
        {
            WriteUInt16(payload, Normalize(data.Start.X, inner.X, inner.Width));
            WriteUInt16(payload, Normalize(data.Start.Y, inner.Y, inner.Height));
            WriteUInt16(payload, Normalize(data.End.X, inner.X, inner.Width));
            WriteUInt16(payload, Normalize(data.End.Y, inner.Y, inner.Height));
        }
        else
        {
            WriteUInt16(payload, Normalize(data.Bounds.X, inner.X, inner.Width));
            WriteUInt16(payload, Normalize(data.Bounds.Y, inner.Y, inner.Height));
            WriteUInt16(payload, Normalize(data.Bounds.Width, 0, inner.Width));
            WriteUInt16(payload, Normalize(data.Bounds.Height, 0, inner.Height));
        }

        payload.AddRange(extra);
        var crc = Crc32(payload.ToArray());
        payload.Add((byte)(crc & 0xFF));
        payload.Add((byte)((crc >> 8) & 0xFF));
        payload.Add((byte)((crc >> 16) & 0xFF));
        payload.Add((byte)((crc >> 24) & 0xFF));
        return payload.ToArray();
    }

    private static byte[] BuildTextExtra(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > ushort.MaxValue)
            bytes = bytes.Take(ushort.MaxValue).ToArray();
        var result = new byte[2 + bytes.Length];
        result[0] = (byte)(bytes.Length & 0xFF);
        result[1] = (byte)((bytes.Length >> 8) & 0xFF);
        Array.Copy(bytes, 0, result, 2, bytes.Length);
        return result;
    }

    private static byte[] EncodeCodeword(byte[] dataBytes, List<int> blockLengths)
    {
        using var output = new MemoryStream();
        var dataOffset = 0;
        foreach (var blockLen in blockLengths)
        {
            var dataLen = blockLen - ParityBytes;
            var toEncode = new int[blockLen];
            for (var i = 0; i < dataLen; i++)
                toEncode[i] = dataBytes[dataOffset + i];
            RsEncoder.encode(toEncode, ParityBytes);
            dataOffset += dataLen;

            var blockBytes = new byte[blockLen];
            for (var i = 0; i < blockLen; i++)
                blockBytes[i] = (byte)toEncode[i];
            output.Write(blockBytes, 0, blockBytes.Length);
        }

        return output.ToArray();
    }

    private static byte[]? DecodeCodeword(byte[] codeword, List<int> blockLengths)
    {
        using var output = new MemoryStream();
        var offset = 0;
        foreach (var blockLen in blockLengths)
        {
            if (blockLen <= ParityBytes)
                return null;
            var dataLen = blockLen - ParityBytes;
            var received = new int[blockLen];
            for (var i = 0; i < blockLen; i++)
                received[i] = codeword[offset + i];

            try
            {
                if (!RsDecoder.decode(received, ParityBytes))
                    return null;
            }
            catch
            {
                return null;
            }

            for (var i = 0; i < dataLen; i++)
                output.WriteByte((byte)received[i]);
            offset += blockLen;
        }

        return output.ToArray();
    }

    private static List<int> ComputeBlocks(int capacityBytes, int parityBytes)
    {
        var blocks = new List<int>();
        if (capacityBytes <= parityBytes)
            return blocks;

        var blockCount = (capacityBytes + 254) / 255;
        var baseSize = capacityBytes / blockCount;
        var remainder = capacityBytes % blockCount;
        for (var i = 0; i < blockCount; i++)
        {
            var len = baseSize + (i < remainder ? 1 : 0);
            if (len <= parityBytes)
                return new List<int>();
            blocks.Add(len);
        }

        return blocks;
    }

    private static IEnumerable<(int C, int R)> EnumerateDataCells(int w, int h)
    {
        var t = CornerBlock;
        for (var r = 1; r <= DataRows; r++)
        for (var c = t; c < w - t; c++)
            yield return (c, r);

        for (var c = w - t + 1; c <= w - 2; c++)
        for (var r = t; r < h - t; r++)
            yield return (c, r);

        for (var r = h - t + 1; r <= h - 2; r++)
        for (var c = t; c < w - t; c++)
            yield return (c, r);

        for (var c = 1; c <= DataRows; c++)
        for (var r = t; r < h - t; r++)
            yield return (c, r);
    }

    private static int DataCellCount(int w, int h) =>
        EnumerateDataCells(w, h).Count();

    private static void AddFinderCells(HashSet<(int C, int R)> cells, int w, int h, int baseC, int baseR)
    {
        for (var br = 0; br < CornerBlock; br++)
        for (var bc = 0; bc < CornerBlock; bc++)
        {
            var fr = br - 1;
            var fc = bc - 1;
            var inFinder = fr is >= 0 and < FinderModules && fc is >= 0 and < FinderModules;
            if (!inFinder)
                continue;

            var black = fr == 0 || fr == FinderModules - 1 || fc == 0 || fc == FinderModules - 1;
            if (black)
                cells.Add((baseC + bc, baseR + br));
        }
    }

    private static ushort Normalize(double value, double start, double length)
    {
        if (length <= 0.0001)
            return 0;
        var normalized = (value - start) / length * 65535.0;
        return (ushort)Math.Clamp((int)Math.Round(normalized), 0, 65535);
    }

    private static double Denormalize(ushort value, double start, double length) =>
        start + value / 65535.0 * length;

    private static byte ClampByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value), 0, 255);

    private static void WriteUInt16(List<byte> list, ushort value)
    {
        list.Add((byte)(value & 0xFF));
        list.Add((byte)((value >> 8) & 0xFF));
    }

    private static ushort ReadUInt16(byte[] data, int offset) =>
        (ushort)(data[offset] | (data[offset + 1] << 8));

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }

        return table;
    }

    // ---------------------------------------------------------------- decoding

    public static string Diagnose(BitmapSource source)
    {
        using var gray = ToGrayMat(source);
        var candidates = FindFinderCandidates(gray);
        return $"finders={candidates.Count}: " +
               string.Join("; ", candidates.Take(10).Select(c =>
                   $"{c.X:F1},{c.Y:F1},m={c.Module:F2}"));
    }

    public static EditableDecodeResult? Decode(BitmapSource source)
    {
        try
        {
            using var gray = ToGrayMat(source);
            var frames = FindAndDecodeFrames(gray);
            if (frames.Count == 0)
                return null;

            using var mask = new Mat(gray.Rows, gray.Cols, MatType.CV_8UC1, Scalar.All(0));
            foreach (var frame in frames)
                DrawFrameMask(mask, frame);
            foreach (var frame in frames)
                DrawObjectMask(mask, frame.Data);

            DilateMask(mask);

            using var bgr = ToBgrMat(source);
            using var inpainted = new Mat();
            Cv2.Inpaint(bgr, mask, inpainted, 3, InpaintTypes.Telea);
            var baseImage = MatToBitmapSource(inpainted);

            return new EditableDecodeResult
            {
                BaseImage = baseImage,
                Objects = frames.Select(f => f.Data).ToList(),
                FrameCount = frames.Count
            };
        }
        catch (Exception ex)
        {
            AppLog.Write("EditableFrame decode failed: " + ex.Message);
            return null;
        }
    }

    private sealed class DecodedFrame
    {
        public EditableObjectData Data { get; init; } = null!;
        public WpfRect Outer { get; init; }
        public WpfRect Inner { get; init; }
    }

    private readonly record struct FinderCandidate(double X, double Y, double Module);

    private static readonly int[] DimensionOffsets = { 0, -1, 1, -2, 2, -3, 3, -4, 4, -5, 5, -6, 6, -7, 7 };

    private static byte[] ExtractGrayBytes(Mat gray)
    {
        var rows = gray.Rows;
        var cols = gray.Cols;
        var step = (int)gray.Step();
        var bytes = new byte[rows * cols];
        var data = gray.Data;
        if (gray.IsContinuous())
        {
            Marshal.Copy(data, bytes, 0, bytes.Length);
        }
        else
        {
            for (var y = 0; y < rows; y++)
                Marshal.Copy(IntPtr.Add(data, y * step), bytes, y * cols, cols);
        }

        return bytes;
    }

    private static List<DecodedFrame> FindAndDecodeFrames(Mat gray)
    {
        var grayBytes = ExtractGrayBytes(gray);
        var cols = gray.Cols;
        var rows = gray.Rows;
        var candidates = FindFinderCandidates(gray);
        var results = new List<DecodedFrame>();
        var seen = new HashSet<(int, int, int, int)>();

        if (candidates.Count < 4)
            return results;

        var n = candidates.Count;
        for (var ia = 0; ia < n; ia++)
        {
            var a = candidates[ia];
            for (var ib = 0; ib < n; ib++)
            {
                if (ib == ia)
                    continue;
                var b = candidates[ib];
                if (b.X - a.X < a.Module * 10.0)
                    continue;
                if (Math.Abs(b.Y - a.Y) > Math.Max(1.5, a.Module * 1.8))
                    continue;
                if (SizeMismatch(a, b))
                    continue;

                for (var ic = 0; ic < n; ic++)
                {
                    if (ic == ia || ic == ib)
                        continue;
                    var c = candidates[ic];
                    if (c.Y - a.Y < a.Module * 10.0)
                        continue;
                    if (Math.Abs(c.X - a.X) > Math.Max(1.5, a.Module * 1.8))
                        continue;
                    if (SizeMismatch(a, c) || SizeMismatch(b, c))
                        continue;

                    var expectedDX = b.X + c.X - a.X;
                    var expectedDY = b.Y + c.Y - a.Y;

                    for (var id = 0; id < n; id++)
                    {
                        if (id == ia || id == ib || id == ic)
                            continue;
                        var d = candidates[id];
                        if (Math.Abs(d.X - expectedDX) > Math.Max(2.0, a.Module * 2.0) ||
                            Math.Abs(d.Y - expectedDY) > Math.Max(2.0, a.Module * 2.0))
                            continue;

                        var decoded = TryDecodeCandidate(grayBytes, cols, rows, a, b, c, d, seen);
                        if (decoded != null)
                            results.Add(decoded);
                    }
                }
            }
        }

        return results
            .GroupBy(f => ((int)Math.Round(f.Outer.X / 4.0), (int)Math.Round(f.Outer.Y / 4.0)))
            .Select(g => g.First())
            .ToList();
    }

    private static bool SizeMismatch(FinderCandidate a, FinderCandidate b)
    {
        var max = Math.Max(a.Module, b.Module);
        var min = Math.Min(a.Module, b.Module);
        return max <= 0 || min / max < 0.7;
    }

    private static List<FinderCandidate> FindFinderCandidates(Mat gray)
    {
        var all = new List<FinderCandidate>();
        foreach (var threshold in new[] { 64, 96, 128, 160, 192 })
        {
            using var binary = new Mat();
            Cv2.Threshold(gray, binary, threshold, 255, ThresholdTypes.BinaryInv);
            Cv2.FindContours(binary, out CvPoint[][] contours, out HierarchyIndex[] hierarchy,
                RetrievalModes.Tree, ContourApproximationModes.ApproxSimple);

            for (var i = 0; i < contours.Length; i++)
            {
                var childIndex = hierarchy[i].Child;
                if (childIndex < 0)
                    continue;

                var outer = Cv2.BoundingRect(contours[i]);
                if (outer.Width < 4 || outer.Height < 4)
                    continue;

                var outerAspect = outer.Width / (double)outer.Height;
                if (outerAspect < 0.65 || outerAspect > 1.55)
                    continue;

                var hole = Cv2.BoundingRect(contours[childIndex]);
                if (hole.Width < 2 || hole.Height < 2)
                    continue;

                var cx = outer.X + outer.Width / 2.0;
                var cy = outer.Y + outer.Height / 2.0;
                if (Math.Abs(hole.X + hole.Width / 2.0 - cx) > outer.Width * 0.28 ||
                    Math.Abs(hole.Y + hole.Height / 2.0 - cy) > outer.Height * 0.28)
                    continue;

                var holeW = hole.Width / (double)outer.Width;
                var holeH = hole.Height / (double)outer.Height;
                if (holeW < 0.32 || holeW > 0.78 || holeH < 0.32 || holeH > 0.78)
                    continue;

                var holeAspect = hole.Width / (double)hole.Height;
                if (holeAspect < 0.5 || holeAspect > 2.0)
                    continue;

                var estimates = new List<double>
                {
                    ((outer.Width + outer.Height) / 2.0) / FinderModules
                };
                var outerArea = Math.Abs(Cv2.ContourArea(contours[i]));
                if (outerArea > 1.0)
                    estimates.Add(Math.Sqrt(outerArea) / FinderModules);
                var holeArea = Math.Abs(Cv2.ContourArea(contours[childIndex]));
                var holeModules = FinderModules - 2;
                if (holeArea > 0.5 && holeModules > 0)
                    estimates.Add(Math.Sqrt(holeArea) / holeModules);

                var module = estimates.Average();
                if (module < 0.45)
                    continue;

                all.Add(new FinderCandidate(cx, cy, module));
            }
        }

        var result = new List<FinderCandidate>();
        foreach (var candidate in all.OrderByDescending(c => c.Module))
        {
            var duplicate = result.Any(r =>
                Math.Abs(r.X - candidate.X) <= Math.Max(1.0, candidate.Module * 0.8) &&
                Math.Abs(r.Y - candidate.Y) <= Math.Max(1.0, candidate.Module * 0.8) &&
                Math.Abs(r.Module - candidate.Module) <= Math.Max(0.15, candidate.Module * 0.25));
            if (!duplicate)
                result.Add(candidate);
            if (result.Count >= 300)
                break;
        }

        return result;
    }

    private static DecodedFrame? TryDecodeCandidate(byte[] gray, int cols, int rows,
        FinderCandidate a, FinderCandidate b, FinderCandidate c, FinderCandidate d,
        HashSet<(int, int, int, int)> seen)
    {
        var avgModule = (a.Module + b.Module + c.Module + d.Module) / 4.0;
        if (avgModule <= 0)
            return null;

        var dx = b.X - a.X;
        var dy = c.Y - a.Y;
        if (dx <= 0 || dy <= 0)
            return null;

        var w0 = (int)Math.Round(dx / avgModule) + CornerBlock;
        var h0 = (int)Math.Round(dy / avgModule) + CornerBlock;
        if (w0 < CornerBlock * 2 + MinDataSideModules || h0 < CornerBlock * 2 + MinDataSideModules)
            return null;

        foreach (var dw in DimensionOffsets)
        {
            var w = w0 + dw;
            if (w < CornerBlock * 2 + MinDataSideModules)
                continue;
            var sx = dx / (w - CornerBlock);
            if (sx <= 0.4 || Math.Abs(sx - avgModule) > avgModule * 0.45)
                continue;

            foreach (var dh in DimensionOffsets)
            {
                var h = h0 + dh;
                if (h < CornerBlock * 2 + MinDataSideModules)
                    continue;
                var sy = dy / (h - CornerBlock);
                if (sy <= 0.4 || Math.Abs(sy - avgModule) > avgModule * 0.45)
                    continue;
                if (Math.Abs(sx - sy) / Math.Max(sx, sy) > 0.3)
                    continue;

                var left = a.X - (CornerBlock / 2.0) * sx;
                var top = a.Y - (CornerBlock / 2.0) * sy;
                var key = ((int)Math.Round(left), (int)Math.Round(top), w, h);
                if (seen.Contains(key))
                    continue;

                var decoded = TryDecodeGrid(gray, cols, rows, left, top, w, h, sx, sy);
                if (decoded == null)
                    continue;

                seen.Add(key);
                return decoded;
            }
        }

        return null;
    }

    private static DecodedFrame? TryDecodeGrid(byte[] gray, int cols, int rows,
        double left, double top, int w, int h, double sx, double sy)
    {
        var cells = EnumerateDataCells(w, h).ToList();
        var capacityBytes = cells.Count / 8;
        if (capacityBytes <= ParityBytes)
            return null;
        var blocks = ComputeBlocks(capacityBytes, ParityBytes);
        if (blocks.Count == 0)
            return null;

        var codeword = new byte[capacityBytes];
        for (var bit = 0; bit < capacityBytes * 8; bit++)
        {
            var cell = cells[bit];
            var px = left + (cell.C + 0.5) * sx;
            var py = top + (cell.R + 0.5) * sy;
            if (IsDarkModule(gray, cols, rows, px, py))
                codeword[bit / 8] |= (byte)(1 << (7 - (bit % 8)));
        }

        var data = DecodeCodeword(codeword, blocks);
        if (data == null)
            return null;

        var inner = new WpfRect(left + CornerBlock * sx, top + CornerBlock * sy,
            (w - 2 * CornerBlock) * sx, (h - 2 * CornerBlock) * sy);
        var parsed = ParsePayload(data, inner);
        if (parsed == null)
            return null;

        return new DecodedFrame
        {
            Data = parsed,
            Outer = new WpfRect(left, top, w * sx, h * sy),
            Inner = inner
        };
    }

    private static bool IsDarkModule(byte[] gray, int cols, int rows, double x, double y)
    {
        var px = (int)Math.Floor(x);
        var py = (int)Math.Floor(y);
        if (px < 0 || py < 0 || px >= cols || py >= rows)
            return false;
        return gray[py * cols + px] < 128;
    }

    private static EditableObjectData? ParsePayload(byte[] data, WpfRect inner)
    {
        if (data.Length < 22)
            return null;
        if (data[0] != (byte)'S' || data[1] != (byte)'K' || data[2] != FormatVersion)
            return null;
        var kindValue = data[3];
        if (kindValue > (byte)EditableObjectKind.Number)
            return null;

        var kind = (EditableObjectKind)kindValue;
        var color = WpfColor.FromRgb(data[4], data[5], data[6]);
        var thickness = data[7] == 0 ? 2 : data[7];
        var arrowSize = data[8] == 0 ? 1.0 : data[8] / 100.0;
        var fontSize = data[9] == 0 ? 32 : data[9];

        var g0 = ReadUInt16(data, 10);
        var g1 = ReadUInt16(data, 12);
        var g2 = ReadUInt16(data, 14);
        var g3 = ReadUInt16(data, 16);

        var extraOffset = 18;
        string text = string.Empty;
        if (kind is EditableObjectKind.Text or EditableObjectKind.Number)
        {
            if (data.Length < extraOffset + 2)
                return null;
            var len = ReadUInt16(data, extraOffset);
            extraOffset += 2;
            if (data.Length < extraOffset + len + 4)
                return null;
            text = Encoding.UTF8.GetString(data, extraOffset, len);
            extraOffset += len;
        }

        if (data.Length < extraOffset + 4)
            return null;
        var expectedCrc = (uint)(data[extraOffset] | (data[extraOffset + 1] << 8) |
                                 (data[extraOffset + 2] << 16) | (data[extraOffset + 3] << 24));
        var actualCrc = Crc32(data.Take(extraOffset).ToArray());
        if (expectedCrc != actualCrc)
            return null;

        var obj = new EditableObjectData
        {
            Kind = kind,
            Color = color,
            Thickness = thickness,
            ArrowSize = arrowSize,
            FontSize = fontSize,
            Text = text
        };

        if (kind is EditableObjectKind.Line or EditableObjectKind.Arrow)
        {
            obj.Start = new WpfPoint(
                Denormalize(g0, inner.X, inner.Width),
                Denormalize(g1, inner.Y, inner.Height));
            obj.End = new WpfPoint(
                Denormalize(g2, inner.X, inner.Width),
                Denormalize(g3, inner.Y, inner.Height));
            obj.Bounds = new WpfRect(
                Math.Min(obj.Start.X, obj.End.X),
                Math.Min(obj.Start.Y, obj.End.Y),
                Math.Max(1, Math.Abs(obj.End.X - obj.Start.X)),
                Math.Max(1, Math.Abs(obj.End.Y - obj.Start.Y)));
        }
        else
        {
            obj.Bounds = new WpfRect(
                Denormalize(g0, inner.X, inner.Width),
                Denormalize(g1, inner.Y, inner.Height),
                Math.Max(1, Denormalize(g2, 0, inner.Width)),
                Math.Max(1, Denormalize(g3, 0, inner.Height)));
        }

        return obj;
    }

    // ---------------------------------------------------------------- inpainting mask

    private static void DrawFrameMask(Mat mask, DecodedFrame frame)
    {
        var outer = ToCvRect(frame.Outer, mask.Cols, mask.Rows);
        var inner = ToCvRect(frame.Inner, mask.Cols, mask.Rows);
        if (outer.Width <= 0 || outer.Height <= 0)
            return;

        Cv2.Rectangle(mask, outer, Scalar.All(255), -1);
        if (inner.Width > 0 && inner.Height > 0)
            Cv2.Rectangle(mask, inner, Scalar.All(0), -1);
    }

    private static CvRect ToCvRect(WpfRect rect, int width, int height)
    {
        var x = Math.Clamp((int)Math.Floor(rect.X), 0, Math.Max(0, width - 1));
        var y = Math.Clamp((int)Math.Floor(rect.Y), 0, Math.Max(0, height - 1));
        var r = Math.Clamp((int)Math.Ceiling(rect.Right), x + 1, width);
        var b = Math.Clamp((int)Math.Ceiling(rect.Bottom), y + 1, height);
        return new CvRect(x, y, r - x, b - y);
    }

    private static void DrawObjectMask(Mat mask, EditableObjectData data)
    {
        var thickness = Math.Max(2, (int)Math.Ceiling(data.Thickness + 2));
        switch (data.Kind)
        {
            case EditableObjectKind.Line:
                Cv2.Line(mask, ToCvPoint(data.Start), ToCvPoint(data.End), Scalar.All(255), thickness + 1);
                break;
            case EditableObjectKind.Arrow:
                DrawArrowMask(mask, data, thickness);
                break;
            case EditableObjectKind.Rectangle:
            {
                var r = ToCvRect(data.Bounds, mask.Cols, mask.Rows);
                Cv2.Rectangle(mask, r, Scalar.All(255), thickness + 1);
                break;
            }
            case EditableObjectKind.Ellipse:
            {
                var center = new CvPoint((int)Math.Round(data.Bounds.X + data.Bounds.Width / 2.0),
                    (int)Math.Round(data.Bounds.Y + data.Bounds.Height / 2.0));
                var axes = new CvSize(Math.Max(1, (int)Math.Round(data.Bounds.Width / 2.0)),
                    Math.Max(1, (int)Math.Round(data.Bounds.Height / 2.0)));
                Cv2.Ellipse(mask, center, axes, 0, 0, 360, Scalar.All(255), thickness + 1);
                break;
            }
            case EditableObjectKind.Number:
            {
                var center = new CvPoint((int)Math.Round(data.Bounds.X + data.Bounds.Width / 2.0),
                    (int)Math.Round(data.Bounds.Y + data.Bounds.Height / 2.0));
                var axes = new CvSize(Math.Max(1, (int)Math.Round(data.Bounds.Width / 2.0)),
                    Math.Max(1, (int)Math.Round(data.Bounds.Height / 2.0)));
                Cv2.Ellipse(mask, center, axes, 0, 0, 360, Scalar.All(255), -1);
                break;
            }
            case EditableObjectKind.Text:
                DrawTextMask(mask, data);
                break;
        }
    }

    private static void DrawArrowMask(Mat mask, EditableObjectData data, int thickness)
    {
        var vector = data.End - data.Start;
        var length = vector.Length;
        if (length < 0.01)
            return;
        var direction = vector / length;
        var perpendicular = new Vector(-direction.Y, direction.X);
        var head = Math.Min(Math.Max(11, data.Thickness * 4.5) * Math.Max(0.5, data.ArrowSize),
            Math.Max(2, length * 0.9));
        var lineEnd = data.End - direction * (head * 0.55);

        Cv2.Line(mask, ToCvPoint(data.Start), ToCvPoint(lineEnd), Scalar.All(255), thickness + 1);

        var p1 = data.End;
        var p2 = data.End - direction * head + perpendicular * (head * 0.45);
        var p3 = data.End - direction * head - perpendicular * (head * 0.45);
        var pts = new[] { ToCvPoint(p1), ToCvPoint(p2), ToCvPoint(p3) };
        Cv2.FillPoly(mask, new[] { pts }, Scalar.All(255));
        Cv2.Polylines(mask, new[] { pts }, true, Scalar.All(255), Math.Max(2, thickness));
    }

    private static void DrawTextMask(Mat mask, EditableObjectData data)
    {
        var w = Math.Max(1, (int)Math.Ceiling(data.Bounds.Width));
        var h = Math.Max(1, (int)Math.Ceiling(data.Bounds.Height));
        if (w > 4000 || h > 4000)
            return;

        try
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new WpfRect(0, 0, w, h));
                var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                    FontWeights.Normal, FontStretches.Normal);
                var formatted = new FormattedText(data.Text ?? string.Empty, CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, Math.Max(1, data.FontSize), Brushes.White, 1.0);
                formatted.MaxTextWidth = Math.Max(1, data.Bounds.Width);
                dc.DrawText(formatted, new WpfPoint(0, 0));
            }

            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var stride = w * 4;
            var pixels = new byte[stride * h];
            bitmap.CopyPixels(pixels, stride, 0);

            var left = (int)Math.Round(data.Bounds.X);
            var top = (int)Math.Round(data.Bounds.Y);
            for (var y = 0; y < h; y++)
            {
                var my = top + y;
                if (my < 0 || my >= mask.Rows)
                    continue;
                for (var x = 0; x < w; x++)
                {
                    var mx = left + x;
                    if (mx < 0 || mx >= mask.Cols)
                        continue;
                    var idx = y * stride + x * 4;
                    var lum = (pixels[idx] + pixels[idx + 1] + pixels[idx + 2]) / 3;
                    if (lum > 40)
                        mask.Set<byte>(my, mx, 255);
                }
            }
        }
        catch
        {
            var r = ToCvRect(data.Bounds, mask.Cols, mask.Rows);
            Cv2.Rectangle(mask, r, Scalar.All(255), -1);
        }
    }

    private static CvPoint ToCvPoint(WpfPoint point) =>
        new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    private static void DilateMask(Mat mask)
    {
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new CvSize(3, 3));
        Cv2.Dilate(mask, mask, kernel, iterations: 1);
    }

    // ---------------------------------------------------------------- OpenCV <-> WPF

    private static Mat ToBgrMat(BitmapSource source)
    {
        BitmapSource bgra = source;
        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
            bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        var width = bgra.PixelWidth;
        var height = bgra.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        using var bgraMat = Mat.FromPixelData(height, width, MatType.CV_8UC4, pixels, stride);
        var bgr = new Mat();
        Cv2.CvtColor(bgraMat, bgr, ColorConversionCodes.BGRA2BGR);
        return bgr;
    }

    private static Mat ToGrayMat(BitmapSource source)
    {
        using var bgr = ToBgrMat(source);
        var gray = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        return gray;
    }

    private static BitmapSource MatToBitmapSource(Mat bgr)
    {
        using var bgra = new Mat();
        Cv2.CvtColor(bgr, bgra, ColorConversionCodes.BGR2BGRA);
        var width = bgra.Cols;
        var height = bgra.Rows;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        System.Runtime.InteropServices.Marshal.Copy(bgra.Data, pixels, 0, pixels.Length);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }
}
