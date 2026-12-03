using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace LocalMediaManager.Bridge;

public sealed record Mp4InspectionResult(
    bool IsSupportedMp4,
    bool NeedsCttsRepair,
    bool IsInterlacedSps,
    string? VideoCodecTag,
    string? AudioCodecTag,
    double DurationSeconds,
    bool HasCtts,
    double CttsZeroRatio,
    string Reason);

internal readonly record struct Mp4HlsSegment(
    int Index,
    int VideoStart,
    int VideoEnd,
    int AudioStart,
    int AudioEnd,
    double DurationSeconds);

internal sealed record H264SpsInfo(
    int Id,
    int ProfileIdc,
    int FrameNumBits,
    int PicOrderCntType,
    int PocLsbBits,
    bool FrameMbsOnly,
    bool SeparateColourPlane);

internal sealed class Mp4TrackData
{
    public required string CodecTag { get; init; }
    public required uint Timescale { get; init; }
    public required long Duration { get; init; }
    public required byte[] SampleEntryBytes { get; init; }
    public required byte[]? AvcC { get; init; }
    public required int NalLengthSize { get; init; }
    public required ushort Width { get; init; }
    public required ushort Height { get; init; }
    public required long[] Dts { get; init; }
    public required uint[] Durations { get; init; }
    public required uint[] Sizes { get; init; }
    public required long[] Offsets { get; init; }
    public required int[] SyncSamples { get; init; }
    public required int[]? ExistingCtts { get; init; }
    public double CttsZeroRatio { get; init; }
}

internal sealed class Mp4HlsTrackIndex
{
    public required string FilePath { get; init; }
    public required long FileLength { get; init; }
    public required DateTime LastWriteUtc { get; init; }
    public required uint MovieTimescale { get; init; }
    public required double DurationSeconds { get; init; }
    public required Mp4TrackData Video { get; init; }
    public required Mp4TrackData? Audio { get; init; }
    public required string? FirstOtherAudioTag { get; init; }
    public required Mp4HlsSegment[] Segments { get; init; }
    public required IReadOnlyDictionary<int, H264SpsInfo> InitialSps { get; init; }
    public required IReadOnlyDictionary<int, int> InitialPps { get; init; }
    public required bool NeedsCttsRepair { get; init; }
    public required bool IsInterlacedSps { get; init; }
    public required string Reason { get; init; }
}

internal sealed class Mp4CttsRepairService
{
    private const double MinSegmentDurationSeconds = 4.0;
    private const int MaxSamplesPerSegment = 600;
    private const int MaxCachedIndexes = 12;
    private const int MaxCachedInspections = 512;

    private readonly object indexLock = new();
    private readonly Dictionary<string, (Mp4HlsTrackIndex Index, LinkedListNode<string> Node)> indexCache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> indexLru = [];
    private readonly ConcurrentDictionary<string, Mp4InspectionResult> inspectionCache = new(StringComparer.Ordinal);

    private static string CacheKey(string fullPath, long length, DateTime lastWriteUtc) =>
        $"{fullPath}|{length}|{lastWriteUtc.Ticks}";

    public Mp4InspectionResult Inspect(string filePath)
    {
        try {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length < 32) {
                return new(false, false, false, null, null, 0, false, 0, "文件不存在或不是有效 MP4");
            }
            string fullPath = Path.GetFullPath(filePath);
            string key = CacheKey(fullPath, info.Length, info.LastWriteTimeUtc);
            if (inspectionCache.TryGetValue(key, out Mp4InspectionResult? cached))
                return cached;

            Mp4HlsTrackIndex? index = TryBuildIndex(fullPath, info.Length, info.LastWriteTimeUtc, out Mp4InspectionResult? earlyFail);
            Mp4InspectionResult result = index is not null
                ? new Mp4InspectionResult(
                    IsSupportedMp4: true,
                    NeedsCttsRepair: index.NeedsCttsRepair,
                    IsInterlacedSps: index.IsInterlacedSps,
                    VideoCodecTag: index.Video.CodecTag,
                    AudioCodecTag: index.Audio?.CodecTag ?? index.FirstOtherAudioTag,
                    DurationSeconds: index.DurationSeconds,
                    HasCtts: index.Video.ExistingCtts is not null,
                    CttsZeroRatio: index.Video.CttsZeroRatio,
                    Reason: index.Reason)
                : earlyFail!;

            if (inspectionCache.Count >= MaxCachedInspections) {
                foreach (string oldKey in inspectionCache.Keys.Take(128))
                    inspectionCache.TryRemove(oldKey, out _);
            }
            inspectionCache[key] = result;
            if (index is not null && index.NeedsCttsRepair) {
                StoreIndexInCache(key, index);
            }
            return result;
        } catch (Exception ex) {
            return new(false, false, false, null, null, 0, false, 0, ex.Message);
        }
    }

    public Mp4HlsTrackIndex? GetOrBuildIndex(string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists || info.Length < 32) return null;
        string fullPath = Path.GetFullPath(filePath);
        string key = CacheKey(fullPath, info.Length, info.LastWriteTimeUtc);
        lock (indexLock) {
            if (indexCache.TryGetValue(key, out var hit)) {
                indexLru.Remove(hit.Node);
                indexLru.AddFirst(hit.Node);
                return hit.Index;
            }
        }
        Mp4HlsTrackIndex? built = TryBuildIndex(fullPath, info.Length, info.LastWriteTimeUtc, out _);
        if (built is not null) StoreIndexInCache(key, built);
        return built;
    }

    private void StoreIndexInCache(string key, Mp4HlsTrackIndex index)
    {
        lock (indexLock) {
            if (indexCache.TryGetValue(key, out var existing)) {
                indexLru.Remove(existing.Node);
                indexCache[key] = (index, existing.Node);
                indexLru.AddFirst(existing.Node);
                return;
            }
            while (indexCache.Count >= MaxCachedIndexes && indexLru.Last is { } last) {
                indexCache.Remove(last.Value);
                indexLru.RemoveLast();
            }
            var node = new LinkedListNode<string>(key);
            indexLru.AddFirst(node);
            indexCache[key] = (index, node);
        }
    }

    public string BuildPlaylist(Mp4HlsTrackIndex index, string querySuffix)
    {
        int targetDuration = index.Segments.Length == 0
            ? 6
            : Math.Max(1, (int)Math.Ceiling(index.Segments.Max(s => s.DurationSeconds)));
        var sb = new StringBuilder(index.Segments.Length * 48 + 256);
        sb.AppendLine("#EXTM3U");
        sb.AppendLine("#EXT-X-VERSION:7");
        sb.AppendLine("#EXT-X-PLAYLIST-TYPE:VOD");
        sb.AppendLine($"#EXT-X-TARGETDURATION:{targetDuration}");
        sb.AppendLine("#EXT-X-MEDIA-SEQUENCE:0");
        sb.AppendLine("#EXT-X-INDEPENDENT-SEGMENTS");
        sb.AppendLine($"#EXT-X-MAP:URI=\"init.mp4{querySuffix}\"");
        foreach (Mp4HlsSegment seg in index.Segments) {
            sb.Append("#EXTINF:")
              .Append(seg.DurationSeconds.ToString("0.000000", CultureInfo.InvariantCulture))
              .AppendLine(",");
            sb.Append("seg-").Append(seg.Index).Append(".m4s").AppendLine(querySuffix);
        }
        sb.AppendLine("#EXT-X-ENDLIST");
        return sb.ToString();
    }

    public byte[] BuildInitSegment(Mp4HlsTrackIndex index)
    {
        using var ms = new MemoryStream(2048);
        // ftyp
        WriteBox(ms, "ftyp", w => {
            WriteTag(w, "isom");
            WriteU32(w, 0x200);
            WriteTag(w, "isom");
            WriteTag(w, "iso5");
            WriteTag(w, "iso6");
            WriteTag(w, "mp41");
        });

        bool hasAudio = index.Audio is not null;
        WriteBox(ms, "moov", moov => {
            WriteFullBox(moov, "mvhd", 0, 0, mvhd => {
                WriteU32(mvhd, 0); // creation
                WriteU32(mvhd, 0); // modification
                WriteU32(mvhd, index.Video.Timescale);
                WriteU32(mvhd, 0); // fragmented movie header duration = 0
                WriteU32(mvhd, 0x00010000); // rate 1.0
                WriteU16(mvhd, 0x0100); // volume 1.0
                WriteZeros(mvhd, 10);
                WriteIdentityMatrix(mvhd);
                WriteZeros(mvhd, 24);
                WriteU32(mvhd, hasAudio ? 3u : 2u);
            });

            WriteTrackInitBox(moov, 1, index.Video, isVideo: true);
            if (index.Audio is not null)
                WriteTrackInitBox(moov, 2, index.Audio, isVideo: false);

            WriteBox(moov, "mvex", mvex => {
                WriteTrex(mvex, 1);
                if (hasAudio) WriteTrex(mvex, 2);
            });
        });

        return ms.ToArray();
    }

    public byte[] BuildMediaSegment(Mp4HlsTrackIndex index, int segmentIndex, CancellationToken token)
    {
        if (segmentIndex < 0 || segmentIndex >= index.Segments.Length)
            throw new ArgumentOutOfRangeException(nameof(segmentIndex));

        Mp4HlsSegment seg = index.Segments[segmentIndex];
        int videoCount = seg.VideoEnd - seg.VideoStart;
        int audioCount = seg.AudioEnd - seg.AudioStart;
        if (videoCount <= 0)
            throw new InvalidOperationException("视频分片样本为空。");

        // Compute sizes & read raw bytes from source file (read-only)
        long totalVideoBytes = 0;
        for (int i = seg.VideoStart; i < seg.VideoEnd; i++)
            totalVideoBytes += index.Video.Sizes[i];
        long totalAudioBytes = 0;
        if (index.Audio is not null && audioCount > 0) {
            for (int i = seg.AudioStart; i < seg.AudioEnd; i++)
                totalAudioBytes += index.Audio.Sizes[i];
        }
        long totalMediaBytes = totalVideoBytes + totalAudioBytes;
        if (totalMediaBytes > 256L * 1024 * 1024)
            throw new InvalidOperationException("分片体积异常过大。");

        var videoSamples = new byte[videoCount][];
        var audioSamples = audioCount > 0 ? new byte[audioCount][] : Array.Empty<byte[]>();
        using (var fs = new FileStream(index.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536)) {
            for (int i = 0; i < videoCount; i++) {
                token.ThrowIfCancellationRequested();
                int sampleIdx = seg.VideoStart + i;
                byte[] buf = new byte[index.Video.Sizes[sampleIdx]];
                ReadExactAt(fs, index.Video.Offsets[sampleIdx], buf);
                videoSamples[i] = buf;
            }
            if (index.Audio is not null && audioCount > 0) {
                for (int i = 0; i < audioCount; i++) {
                    token.ThrowIfCancellationRequested();
                    int sampleIdx = seg.AudioStart + i;
                    byte[] buf = new byte[index.Audio.Sizes[sampleIdx]];
                    ReadExactAt(fs, index.Audio.Offsets[sampleIdx], buf);
                    audioSamples[i] = buf;
                }
            }
        }

        // Compute CTTS composition offsets per IDR sub-GOP via ITU-T H.264 POC order
        int[] cttsOffsets = ComputeVideoCttsOffsets(index, seg, videoSamples);
        HashSet<int> keyframeSet = [];
        for (int s = 0; s < index.Video.SyncSamples.Length; s++) {
            int sampleIdx = index.Video.SyncSamples[s];
            if (sampleIdx >= seg.VideoStart && sampleIdx < seg.VideoEnd)
                keyframeSet.Add(sampleIdx);
        }

        // Build moof first with placeholder trun data_offsets, then patch exact offsets once moof.Length is known.
        bool hasAudio = index.Audio is not null && audioCount > 0;
        long videoDataOffsetPos = -1;
        long audioDataOffsetPos = -1;

        byte[] moofBytes;
        using (var moofStream = new MemoryStream(Math.Max(1024, (videoCount * 16) + (audioCount * 8) + 256))) {
            WriteBox(moofStream, "moof", moof => {
                WriteFullBox(moof, "mfhd", 0, 0, mfhd => {
                    WriteU32(mfhd, (uint)(segmentIndex + 1));
                });

                // Video traf
                WriteBox(moof, "traf", traf => {
                    // tfhd: flags = 0x020000 (default-base-is-moof)
                    WriteFullBox(traf, "tfhd", 0, 0x020000, tfhd => WriteU32(tfhd, 1));
                    // tfdt v1: 64-bit baseMediaDecodeTime
                    WriteFullBox(traf, "tfdt", 1, 0, tfdt => WriteU64(tfdt, (ulong)index.Video.Dts[seg.VideoStart]));
                    // trun v1: data-offset (0x01) + duration (0x100) + size (0x200) + flags (0x400) + ctts (0x800) = 0x0F01
                    WriteFullBox(traf, "trun", 1, 0x000F01, trun => {
                        WriteU32(trun, (uint)videoCount);
                        videoDataOffsetPos = trun.Position;
                        WriteI32(trun, 0); // patched after moof finishes
                        for (int i = 0; i < videoCount; i++) {
                            int sampleIdx = seg.VideoStart + i;
                            bool isKey = keyframeSet.Contains(sampleIdx) || i == 0;
                            WriteU32(trun, index.Video.Durations[sampleIdx]);
                            WriteU32(trun, index.Video.Sizes[sampleIdx]);
                            // ISO BMFF sample_flags: sync=0x02000000, non-sync(depends on I/P)=0x01010000
                            WriteU32(trun, isKey ? 0x02000000u : 0x01010000u);
                            WriteI32(trun, cttsOffsets[i]);
                        }
                    });
                });

                if (hasAudio) {
                    WriteBox(moof, "traf", traf => {
                        WriteFullBox(traf, "tfhd", 0, 0x020000, tfhd => WriteU32(tfhd, 2));
                        WriteFullBox(traf, "tfdt", 1, 0, tfdt => WriteU64(tfdt, (ulong)index.Audio!.Dts[seg.AudioStart]));
                        // trun v0: data-offset (0x01) + duration (0x100) + size (0x200) = 0x0301
                        WriteFullBox(traf, "trun", 0, 0x000301, trun => {
                            WriteU32(trun, (uint)audioCount);
                            audioDataOffsetPos = trun.Position;
                            WriteI32(trun, 0); // patched after moof finishes
                            for (int i = 0; i < audioCount; i++) {
                                int sampleIdx = seg.AudioStart + i;
                                WriteU32(trun, index.Audio!.Durations[sampleIdx]);
                                WriteU32(trun, index.Audio!.Sizes[sampleIdx]);
                            }
                        });
                    });
                }
            });

            moofBytes = moofStream.ToArray();
        }

        int mdatHeaderSize = totalMediaBytes + 8 <= uint.MaxValue ? 8 : 16;
        int videoDataOffset = moofBytes.Length + mdatHeaderSize;
        BinaryPrimitives.WriteInt32BigEndian(moofBytes.AsSpan((int)videoDataOffsetPos, 4), videoDataOffset);
        if (hasAudio && audioDataOffsetPos >= 0) {
            long audioOffset = videoDataOffset + totalVideoBytes;
            BinaryPrimitives.WriteInt32BigEndian(moofBytes.AsSpan((int)audioDataOffsetPos, 4), checked((int)audioOffset));
        }

        byte[] output = new byte[moofBytes.Length + mdatHeaderSize + totalMediaBytes];
        Buffer.BlockCopy(moofBytes, 0, output, 0, moofBytes.Length);
        int pos = moofBytes.Length;
        if (mdatHeaderSize == 8) {
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(pos, 4), (uint)(totalMediaBytes + 8));
            output[pos + 4] = (byte)'m';
            output[pos + 5] = (byte)'d';
            output[pos + 6] = (byte)'a';
            output[pos + 7] = (byte)'t';
        } else {
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(pos, 4), 1u);
            output[pos + 4] = (byte)'m';
            output[pos + 5] = (byte)'d';
            output[pos + 6] = (byte)'a';
            output[pos + 7] = (byte)'t';
            BinaryPrimitives.WriteUInt64BigEndian(output.AsSpan(pos + 8, 8), (ulong)(totalMediaBytes + 16));
        }
        pos += mdatHeaderSize;
        for (int i = 0; i < videoCount; i++) {
            Buffer.BlockCopy(videoSamples[i], 0, output, pos, videoSamples[i].Length);
            pos += videoSamples[i].Length;
        }
        for (int i = 0; i < audioCount; i++) {
            Buffer.BlockCopy(audioSamples[i], 0, output, pos, audioSamples[i].Length);
            pos += audioSamples[i].Length;
        }
        return output;
    }

    private static int[] ComputeVideoCttsOffsets(Mp4HlsTrackIndex index, Mp4HlsSegment seg, byte[][] videoSamples)
    {
        int count = videoSamples.Length;
        int[] result = new int[count];
        var spsStore = new H264ParameterStore(index.InitialSps, index.InitialPps);
        var slices = new H264SliceInfo[count];
        for (int i = 0; i < count; i++) {
            slices[i] = H264PocParser.ParseSampleSlice(videoSamples[i], index.Video.NalLengthSize, spsStore);
        }

        // Partition the segment into IDR-delimited sub-GOPs and unwrap POC + assign exact rank DTS offsets
        int subStart = 0;
        while (subStart < count) {
            int subEnd = subStart + 1;
            while (subEnd < count && !slices[subEnd].IsIdr)
                subEnd++;

            int subLen = subEnd - subStart;
            if (index.Video.ExistingCtts is not null && subLen > 1) {
                int nonZero = 0;
                for (int i = subStart; i < subEnd; i++) {
                    if (index.Video.ExistingCtts[seg.VideoStart + i] != 0)
                        nonZero++;
                }
                if (nonZero * 2 >= subLen) {
                    for (int i = subStart; i < subEnd; i++)
                        result[i] = index.Video.ExistingCtts[seg.VideoStart + i];
                    subStart = subEnd;
                    continue;
                }
            }

            bool canUsePoc = slices[subStart].HasSlice && slices[subStart].PicOrderCntType == 0;
            if (!canUsePoc || subLen <= 1) {
                subStart = subEnd;
                continue;
            }

            var displayOrder = new (long FullPoc, int SubIndex)[subLen];
            long prevPocMsb = 0;
            int prevPocLsb = 0;
            for (int k = 0; k < subLen; k++) {
                int segSampleIdx = subStart + k;
                H264SliceInfo sl = slices[segSampleIdx];
                if (!sl.HasSlice || sl.PicOrderCntType != 0) {
                    canUsePoc = false;
                    break;
                }
                long fullPoc;
                if (sl.IsIdr) {
                    prevPocMsb = 0;
                    prevPocLsb = 0;
                    fullPoc = sl.PocLsb;
                } else {
                    int maxPocLsb = sl.MaxPocLsb;
                    int lsb = sl.PocLsb;
                    long pocMsb;
                    if (lsb < prevPocLsb && (prevPocLsb - lsb) >= (maxPocLsb / 2))
                        pocMsb = prevPocMsb + maxPocLsb;
                    else if (lsb > prevPocLsb && (lsb - prevPocLsb) > (maxPocLsb / 2))
                        pocMsb = prevPocMsb - maxPocLsb;
                    else
                        pocMsb = prevPocMsb;
                    fullPoc = pocMsb + lsb;
                    if (sl.NalRefIdc != 0) {
                        prevPocMsb = pocMsb;
                        prevPocLsb = lsb;
                    }
                }
                displayOrder[k] = (fullPoc, k);
            }

            if (!canUsePoc) {
                subStart = subEnd;
                continue;
            }

            Array.Sort(displayOrder, static (a, b) => {
                int c = a.FullPoc.CompareTo(b.FullPoc);
                return c != 0 ? c : a.SubIndex.CompareTo(b.SubIndex);
            });

            // Assign each decode-order frame the DTS slot of its display rank
            for (int rank = 0; rank < subLen; rank++) {
                int decodeSubIdx = displayOrder[rank].SubIndex;
                long decodeDts = index.Video.Dts[seg.VideoStart + subStart + decodeSubIdx];
                long displayDts = index.Video.Dts[seg.VideoStart + subStart + rank];
                long delta = displayDts - decodeDts;
                result[subStart + decodeSubIdx] = (int)Math.Clamp(delta, int.MinValue, int.MaxValue);
            }
            subStart = subEnd;
        }
        return result;
    }

    private static Mp4HlsTrackIndex? TryBuildIndex(string fullPath, long fileLength, DateTime lastWriteUtc, out Mp4InspectionResult? failureResult)
    {
        failureResult = null;
        using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);

        long moovPayloadStart = -1;
        long moovPayloadEnd = -1;
        long pos = 0;
        byte[] header = new byte[16];
        bool seenFtyp = false;

        while (pos + 8 <= fileLength) {
            fs.Position = pos;
            int read = fs.Read(header, 0, 8);
            if (read < 8) break;
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
            string type = Encoding.ASCII.GetString(header, 4, 4);
            long boxSize;
            int hdrSize = 8;
            if (size32 == 1) {
                if (pos + 16 > fileLength) break;
                if (fs.Read(header, 8, 8) < 8) break;
                boxSize = (long)BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8, 8));
                hdrSize = 16;
            } else if (size32 == 0) {
                boxSize = fileLength - pos;
            } else {
                boxSize = size32;
            }
            if (boxSize < hdrSize || pos + boxSize > fileLength) break;

            if (type == "ftyp") seenFtyp = true;
            if (type == "moov") {
                moovPayloadStart = pos + hdrSize;
                moovPayloadEnd = pos + boxSize;
                break;
            }
            pos += boxSize;
        }

        if (!seenFtyp || moovPayloadStart < 0 || moovPayloadEnd - moovPayloadStart > 128L * 1024 * 1024) {
            failureResult = new(false, false, false, null, null, 0, false, 0, "未找到有效的 MP4 moov 索引");
            return null;
        }

        int moovLen = checked((int)(moovPayloadEnd - moovPayloadStart));
        byte[] moovBuf = new byte[moovLen];
        ReadExactAt(fs, moovPayloadStart, moovBuf);

        uint movieTimescale = 1000;
        long movieDuration = 0;
        Mp4TrackData? videoTrack = null;
        Mp4TrackData? audioTrack = null;
        string? firstOtherAudioTag = null;

        foreach (var box in EnumerateBoxes(moovBuf, 0, moovBuf.Length)) {
            if (box.Type == "mvhd") {
                ParseMvhd(moovBuf.AsSpan(box.PayloadStart, box.PayloadLength), out movieTimescale, out movieDuration);
            } else if (box.Type == "trak") {
                ParsedTrack? parsed = ParseTrak(moovBuf, box.PayloadStart, box.PayloadLength);
                if (parsed is null) continue;
                if (parsed.HandlerType == "vide" && videoTrack is null) {
                    videoTrack = parsed.Track;
                } else if (parsed.HandlerType == "soun") {
                    if (parsed.Track.CodecTag == "mp4a" && audioTrack is null)
                        audioTrack = parsed.Track;
                    else if (firstOtherAudioTag is null)
                        firstOtherAudioTag = parsed.Track.CodecTag;
                }
            }
        }

        if (videoTrack is null || videoTrack.Sizes.Length == 0 || videoTrack.Timescale == 0) {
            failureResult = new(false, false, false, videoTrack?.CodecTag, audioTrack?.CodecTag ?? firstOtherAudioTag, 0, false, 0, "MP4 缺少有效视频轨道");
            return null;
        }

        double durationSec = videoTrack.Duration > 0 && videoTrack.Timescale > 0
            ? videoTrack.Duration / (double)videoTrack.Timescale
            : (movieDuration > 0 && movieTimescale > 0 ? movieDuration / (double)movieTimescale : 0);
        if (durationSec <= 0 && videoTrack.Dts.Length > 0) {
            long lastEnd = videoTrack.Dts[^1] + videoTrack.Durations[^1];
            durationSec = lastEnd / (double)videoTrack.Timescale;
        }

        var initialSps = new Dictionary<int, H264SpsInfo>();
        var initialPps = new Dictionary<int, int>();
        bool isInterlacedSps = false;
        if (videoTrack.AvcC is not null && (videoTrack.CodecTag is "avc1" or "avc3")) {
            H264PocParser.ParseAvcC(videoTrack.AvcC, initialSps, initialPps);
            isInterlacedSps = initialSps.Values.Any(s => !s.FrameMbsOnly);
        }

        bool isAvc = videoTrack.CodecTag is "avc1" or "avc3";
        bool browserAudioOk = (audioTrack is not null || firstOtherAudioTag is null);
        bool hasCtts = videoTrack.ExistingCtts is not null;
        double zeroRatio = videoTrack.CttsZeroRatio;

        bool needsCttsRepair = false;
        string reason = "无需修复";

        if (isAvc && browserAudioOk && videoTrack.AvcC is not null && videoTrack.SyncSamples.Length > 0
            && (!hasCtts || zeroRatio >= 0.25)) {
            var spsStore = new H264ParameterStore(initialSps, initialPps);
            int[] syncIndices = videoTrack.SyncSamples;
            int[] probeStarts = [
                0,
                syncIndices.Length > 4 ? syncIndices.Length / 4 : -1,
                syncIndices.Length > 8 ? syncIndices.Length / 2 : -1,
            ];

            bool sawBFrameReorderOnZeroCtts = false;
            bool sawInterlacedSlice = isInterlacedSps;
            foreach (int syncPos in probeStarts) {
                if (syncPos < 0 || syncPos >= syncIndices.Length) continue;
                int startSample = syncIndices[syncPos];
                int endSample = Math.Min(videoTrack.Sizes.Length, startSample + 48);
                int prevLsb = -1;
                long prevMsb = 0;
                long lastPoc = long.MinValue;
                bool resetDone = false;

                for (int s = startSample; s < endSample; s++) {
                    if (videoTrack.Sizes[s] == 0 || videoTrack.Sizes[s] > 4 * 1024 * 1024) continue;
                    byte[] sampleBuf = new byte[videoTrack.Sizes[s]];
                    ReadExactAt(fs, videoTrack.Offsets[s], sampleBuf);
                    H264SliceInfo sl = H264PocParser.ParseSampleSlice(sampleBuf, videoTrack.NalLengthSize, spsStore);
                    if (!sl.HasSlice) continue;
                    if (!sl.FrameMbsOnly) {
                        sawInterlacedSlice = true;
                        break;
                    }
                    if (sl.PicOrderCntType != 0) continue;

                    long poc;
                    if (sl.IsIdr || !resetDone) {
                        prevMsb = 0;
                        prevLsb = sl.PocLsb;
                        poc = sl.PocLsb;
                        resetDone = true;
                        lastPoc = poc;
                        continue;
                    }
                    int maxPoc = sl.MaxPocLsb;
                    long msb = prevMsb;
                    if (sl.PocLsb < prevLsb && (prevLsb - sl.PocLsb) >= (maxPoc / 2))
                        msb = prevMsb + maxPoc;
                    else if (sl.PocLsb > prevLsb && (sl.PocLsb - prevLsb) > (maxPoc / 2))
                        msb = prevMsb - maxPoc;
                    poc = msb + sl.PocLsb;
                    if (sl.NalRefIdc != 0) {
                        prevMsb = msb;
                        prevLsb = sl.PocLsb;
                    }

                    bool thisSampleCttsZero = videoTrack.ExistingCtts is null || videoTrack.ExistingCtts[s] == 0;
                    if (poc < lastPoc && thisSampleCttsZero) {
                        sawBFrameReorderOnZeroCtts = true;
                        break;
                    }
                    lastPoc = poc;
                }
                if (sawInterlacedSlice) break;
            }

            isInterlacedSps = sawInterlacedSlice;
            if (!isInterlacedSps && sawBFrameReorderOnZeroCtts) {
                needsCttsRepair = true;
                reason = hasCtts
                    ? $"检测到 B 帧时间偏移归零 ({zeroRatio:P0})，自动无损重建显示时间戳"
                    : "检测到缺失 ctts 时间偏移表，自动无损重建显示时间戳";
            } else if (isInterlacedSps) {
                reason = "检测到隔行 H.264 编码，需要反交错转码";
            }
        } else if (isInterlacedSps) {
            reason = "检测到隔行 H.264 编码，需要反交错转码";
        }

        Mp4HlsSegment[] segments = BuildSegments(videoTrack, audioTrack);
        return new Mp4HlsTrackIndex {
            FilePath = fullPath,
            FileLength = fileLength,
            LastWriteUtc = lastWriteUtc,
            MovieTimescale = movieTimescale,
            DurationSeconds = durationSec,
            Video = videoTrack,
            Audio = audioTrack,
            FirstOtherAudioTag = firstOtherAudioTag,
            Segments = segments,
            InitialSps = initialSps,
            InitialPps = initialPps,
            NeedsCttsRepair = needsCttsRepair,
            IsInterlacedSps = isInterlacedSps,
            Reason = reason,
        };
    }

    private static Mp4HlsSegment[] BuildSegments(Mp4TrackData video, Mp4TrackData? audio)
    {
        if (video.Sizes.Length == 0) return [];
        int[] syncs = video.SyncSamples.Length > 0 ? video.SyncSamples : [0];
        if (syncs[0] != 0) {
            syncs = [0, .. syncs];
        }

        var rawRanges = new List<(int VideoStart, int VideoEnd)>(syncs.Length);
        int gopIdx = 0;
        while (gopIdx < syncs.Length) {
            int startSample = syncs[gopIdx];
            long startDts = video.Dts[startSample];
            int nextGopIdx = gopIdx + 1;
            while (nextGopIdx < syncs.Length) {
                int candidateSample = syncs[nextGopIdx];
                double spanSec = (video.Dts[candidateSample] - startDts) / (double)video.Timescale;
                int sampleCount = candidateSample - startSample;
                if (spanSec >= MinSegmentDurationSeconds || sampleCount >= MaxSamplesPerSegment)
                    break;
                nextGopIdx++;
            }
            int endSample = nextGopIdx < syncs.Length ? syncs[nextGopIdx] : video.Sizes.Length;
            if (endSample > startSample)
                rawRanges.Add((startSample, endSample));
            gopIdx = nextGopIdx;
        }

        var segments = new Mp4HlsSegment[rawRanges.Count];
        int audioCursor = 0;
        int totalAudio = audio?.Sizes.Length ?? 0;

        for (int i = 0; i < rawRanges.Count; i++) {
            var (vStart, vEnd) = rawRanges[i];
            long endVideoTs = vEnd < video.Sizes.Length
                ? video.Dts[vEnd]
                : (video.Dts[vEnd - 1] + video.Durations[vEnd - 1]);
            double durSec = Math.Max(0.04, (endVideoTs - video.Dts[vStart]) / (double)video.Timescale);

            int aStart = audioCursor;
            if (audio is not null && totalAudio > 0) {
                if (i == rawRanges.Count - 1) {
                    audioCursor = totalAudio;
                } else {
                    double endTimeSec = endVideoTs / (double)video.Timescale;
                    while (audioCursor < totalAudio && (audio.Dts[audioCursor] / (double)audio.Timescale) < endTimeSec)
                        audioCursor++;
                }
            }
            segments[i] = new Mp4HlsSegment(i, vStart, vEnd, aStart, audioCursor, durSec);
        }
        return segments;
    }

    private sealed record ParsedTrack(string HandlerType, Mp4TrackData Track);

    private static ParsedTrack? ParseTrak(byte[] buf, int start, int length)
    {
        foreach (var box in EnumerateBoxes(buf, start, start + length)) {
            if (box.Type != "mdia") continue;
            uint timescale = 0;
            long duration = 0;
            string handlerType = string.Empty;
            int stblStart = -1;
            int stblLen = 0;

            foreach (var m in EnumerateBoxes(buf, box.PayloadStart, box.PayloadEnd)) {
                if (m.Type == "mdhd") {
                    ParseMdhd(buf.AsSpan(m.PayloadStart, m.PayloadLength), out timescale, out duration);
                } else if (m.Type == "hdlr" && m.PayloadLength >= 12) {
                    handlerType = Encoding.ASCII.GetString(buf, m.PayloadStart + 8, 4);
                } else if (m.Type == "minf") {
                    foreach (var mi in EnumerateBoxes(buf, m.PayloadStart, m.PayloadEnd)) {
                        if (mi.Type == "stbl") {
                            stblStart = mi.PayloadStart;
                            stblLen = mi.PayloadLength;
                        }
                    }
                }
            }

            if (handlerType is not ("vide" or "soun") || stblStart < 0 || timescale == 0)
                return null;

            Mp4TrackData? data = ParseStbl(buf, stblStart, stblStart + stblLen, handlerType, timescale, duration);
            return data is null ? null : new ParsedTrack(handlerType, data);
        }
        return null;
    }

    private static Mp4TrackData? ParseStbl(byte[] buf, int start, int end, string handlerType, uint timescale, long duration)
    {
        string codecTag = string.Empty;
        byte[] sampleEntryBytes = [];
        byte[]? avcC = null;
        int nalLengthSize = 4;
        ushort width = 0;
        ushort height = 0;

        long[]? dts = null;
        uint[]? durations = null;
        int[] syncSamples = [];
        int[]? existingCtts = null;
        double cttsZeroRatio = 0;
        uint[]? sizes = null;
        var stscEntries = new List<(uint FirstChunk, uint SamplesPerChunk)>();
        long[]? chunkOffsets = null;

        foreach (var box in EnumerateBoxes(buf, start, end)) {
            ReadOnlySpan<byte> payload = buf.AsSpan(box.PayloadStart, box.PayloadLength);
            switch (box.Type) {
                case "stsd":
                    if (payload.Length < 16) break;
                    int entryStart = box.PayloadStart + 8;
                    uint entrySize = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(entryStart, 4));
                    if (entrySize < 16 || entryStart + entrySize > box.PayloadEnd) break;
                    codecTag = Encoding.ASCII.GetString(buf, entryStart + 4, 4);
                    sampleEntryBytes = buf.AsSpan(entryStart, (int)entrySize).ToArray();
                    if (handlerType == "vide" && entrySize >= 86) {
                        width = BinaryPrimitives.ReadUInt16BigEndian(sampleEntryBytes.AsSpan(32, 2));
                        height = BinaryPrimitives.ReadUInt16BigEndian(sampleEntryBytes.AsSpan(34, 2));
                        if (codecTag is "avc1" or "avc3") {
                            foreach (var child in EnumerateBoxes(sampleEntryBytes, 86, sampleEntryBytes.Length)) {
                                if (child.Type == "avcC" && child.PayloadLength >= 7) {
                                    avcC = sampleEntryBytes.AsSpan(child.PayloadStart, child.PayloadLength).ToArray();
                                    nalLengthSize = (avcC[4] & 0x03) + 1;
                                    break;
                                }
                            }
                        }
                    }
                    break;

                case "stsz":
                    if (payload.Length < 12) break;
                    uint uniformSize = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    uint sampleCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8, 4));
                    if (sampleCount == 0 || sampleCount > 2_000_000) break;
                    sizes = new uint[sampleCount];
                    if (uniformSize > 0) {
                        Array.Fill(sizes, uniformSize);
                    } else {
                        if (payload.Length < 12 + sampleCount * 4) { sizes = null; break; }
                        for (int i = 0; i < sampleCount; i++)
                            sizes[i] = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12 + i * 4, 4));
                    }
                    break;

                case "stts":
                    if (payload.Length < 8) break;
                    uint sttsCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + sttsCount * 8) break;
                    var totalSamplesLong = 0L;
                    for (int i = 0; i < sttsCount; i++)
                        totalSamplesLong += BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 8, 4));
                    if (totalSamplesLong <= 0 || totalSamplesLong > 2_000_000) break;
                    dts = new long[totalSamplesLong];
                    durations = new uint[totalSamplesLong];
                    int sIdx = 0;
                    long curDts = 0;
                    for (int i = 0; i < sttsCount; i++) {
                        uint cnt = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 8, 4));
                        uint delta = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12 + i * 8, 4));
                        for (uint k = 0; k < cnt; k++) {
                            dts[sIdx] = curDts;
                            durations[sIdx] = delta;
                            curDts += delta;
                            sIdx++;
                        }
                    }
                    break;

                case "stss":
                    if (payload.Length < 8) break;
                    uint stssCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + stssCount * 4) break;
                    var list = new List<int>((int)stssCount);
                    for (int i = 0; i < stssCount; i++) {
                        uint oneBased = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 4, 4));
                        if (oneBased > 0) list.Add((int)(oneBased - 1));
                    }
                    syncSamples = list.Distinct().Order().ToArray();
                    break;

                case "ctts":
                    if (payload.Length < 8) break;
                    byte cttsVersion = payload[0];
                    uint cttsEntries = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + cttsEntries * 8) break;
                    long cttsTotal = 0;
                    for (int i = 0; i < cttsEntries; i++)
                        cttsTotal += BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 8, 4));
                    if (cttsTotal <= 0 || cttsTotal > 2_000_000) break;
                    existingCtts = new int[cttsTotal];
                    int cIdx = 0;
                    int zeros = 0;
                    for (int i = 0; i < cttsEntries; i++) {
                        uint cnt = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 8, 4));
                        int off = cttsVersion == 1
                            ? BinaryPrimitives.ReadInt32BigEndian(payload.Slice(12 + i * 8, 4))
                            : unchecked((int)BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12 + i * 8, 4)));
                        if (off == 0) zeros += (int)cnt;
                        for (uint k = 0; k < cnt; k++)
                            existingCtts[cIdx++] = off;
                    }
                    cttsZeroRatio = zeros / (double)cttsTotal;
                    break;

                case "stsc":
                    if (payload.Length < 8) break;
                    uint stscCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + stscCount * 12) break;
                    for (int i = 0; i < stscCount; i++) {
                        uint firstChunk = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 12, 4));
                        uint spc = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12 + i * 12, 4));
                        stscEntries.Add((firstChunk, spc));
                    }
                    break;

                case "stco":
                    if (payload.Length < 8) break;
                    uint stcoCount = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + stcoCount * 4) break;
                    chunkOffsets = new long[stcoCount];
                    for (int i = 0; i < stcoCount; i++)
                        chunkOffsets[i] = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(8 + i * 4, 4));
                    break;

                case "co64":
                    if (payload.Length < 8) break;
                    uint co64Count = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (payload.Length < 8 + co64Count * 8) break;
                    chunkOffsets = new long[co64Count];
                    for (int i = 0; i < co64Count; i++)
                        chunkOffsets[i] = (long)BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(8 + i * 8, 8));
                    break;
            }
        }

        if (string.IsNullOrEmpty(codecTag) || sizes is null || dts is null || durations is null || chunkOffsets is null || stscEntries.Count == 0)
            return null;

        int n = sizes.Length;
        if (dts.Length != n) return null;
        if (existingCtts is not null && existingCtts.Length < n) {
            int[] padded = new int[n];
            Array.Copy(existingCtts, padded, existingCtts.Length);
            int missing = n - existingCtts.Length;
            int prevZeros = (int)Math.Round(cttsZeroRatio * existingCtts.Length);
            existingCtts = padded;
            cttsZeroRatio = (prevZeros + missing) / (double)n;
        }

        long[] offsets = new long[n];
        int samplePos = 0;
        for (int r = 0; r < stscEntries.Count && samplePos < n; r++) {
            uint startChunk = stscEntries[r].FirstChunk; // 1-based
            uint endChunkExclusive = (r + 1 < stscEntries.Count)
                ? stscEntries[r + 1].FirstChunk
                : (uint)(chunkOffsets.Length + 1);
            uint spc = stscEntries[r].SamplesPerChunk;
            for (uint c = startChunk; c < endChunkExclusive && samplePos < n; c++) {
                int chunkIdx = (int)c - 1;
                if (chunkIdx < 0 || chunkIdx >= chunkOffsets.Length) return null;
                long off = chunkOffsets[chunkIdx];
                for (uint k = 0; k < spc && samplePos < n; k++) {
                    offsets[samplePos] = off;
                    off += sizes[samplePos];
                    samplePos++;
                }
            }
        }
        if (samplePos != n) return null;

        return new Mp4TrackData {
            CodecTag = codecTag,
            Timescale = timescale,
            Duration = duration,
            SampleEntryBytes = sampleEntryBytes,
            AvcC = avcC,
            NalLengthSize = nalLengthSize,
            Width = width,
            Height = height,
            Dts = dts,
            Durations = durations,
            Sizes = sizes,
            Offsets = offsets,
            SyncSamples = syncSamples,
            ExistingCtts = existingCtts,
            CttsZeroRatio = cttsZeroRatio,
        };
    }

    private static void ParseMvhd(ReadOnlySpan<byte> payload, out uint timescale, out long duration)
    {
        timescale = 1000;
        duration = 0;
        if (payload.Length < 4) return;
        byte version = payload[0];
        if (version == 0 && payload.Length >= 20) {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            duration = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
        } else if (version == 1 && payload.Length >= 32) {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            duration = (long)BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(24, 8));
        }
        if (timescale == 0) timescale = 1000;
    }

    private static void ParseMdhd(ReadOnlySpan<byte> payload, out uint timescale, out long duration)
    {
        timescale = 0;
        duration = 0;
        if (payload.Length < 4) return;
        byte version = payload[0];
        if (version == 0 && payload.Length >= 20) {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
            duration = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
        } else if (version == 1 && payload.Length >= 32) {
            timescale = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(20, 4));
            duration = (long)BinaryPrimitives.ReadUInt64BigEndian(payload.Slice(24, 8));
        }
    }

    private readonly record struct BoxSpan(string Type, int PayloadStart, int PayloadEnd)
    {
        public int PayloadLength => PayloadEnd - PayloadStart;
    }

    private static List<BoxSpan> EnumerateBoxes(byte[] buf, int start, int end)
    {
        var boxes = new List<BoxSpan>();
        int pos = start;
        while (pos + 8 <= end) {
            uint size32 = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(pos, 4));
            string type = Encoding.ASCII.GetString(buf, pos + 4, 4);
            long size = size32;
            int hdr = 8;
            if (size32 == 1) {
                if (pos + 16 > end) break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(pos + 8, 8));
                hdr = 16;
            } else if (size32 == 0) {
                size = end - pos;
            }
            if (size < hdr || pos + size > end) break;
            boxes.Add(new BoxSpan(type, pos + hdr, pos + (int)size));
            pos += (int)size;
        }
        return boxes;
    }

    private static void ReadExactAt(FileStream fs, long offset, byte[] dest)
    {
        fs.Position = offset;
        int remaining = dest.Length;
        int pos = 0;
        while (remaining > 0) {
            int n = fs.Read(dest, pos, remaining);
            if (n <= 0) throw new EndOfStreamException("读取 MP4 数据时提前遇到文件结尾。");
            pos += n;
            remaining -= n;
        }
    }

    private static void WriteTrackInitBox(Stream parent, uint trackId, Mp4TrackData track, bool isVideo)
    {
        WriteBox(parent, "trak", trak => {
            WriteFullBox(trak, "tkhd", 0, 0x07, tkhd => {
                WriteU32(tkhd, 0);
                WriteU32(tkhd, 0);
                WriteU32(tkhd, trackId);
                WriteU32(tkhd, 0);
                WriteU32(tkhd, 0); // duration = 0 in fragmented init
                WriteZeros(tkhd, 8);
                WriteU16(tkhd, 0);
                WriteU16(tkhd, 0);
                WriteU16(tkhd, isVideo ? (ushort)0 : (ushort)0x0100);
                WriteU16(tkhd, 0);
                WriteIdentityMatrix(tkhd);
                WriteU32(tkhd, isVideo ? ((uint)track.Width << 16) : 0u);
                WriteU32(tkhd, isVideo ? ((uint)track.Height << 16) : 0u);
            });
            WriteBox(trak, "mdia", mdia => {
                WriteFullBox(mdia, "mdhd", 0, 0, mdhd => {
                    WriteU32(mdhd, 0);
                    WriteU32(mdhd, 0);
                    WriteU32(mdhd, track.Timescale);
                    WriteU32(mdhd, 0);
                    WriteU16(mdhd, 0x55C4); // und
                    WriteU16(mdhd, 0);
                });
                WriteFullBox(mdia, "hdlr", 0, 0, hdlr => {
                    WriteU32(hdlr, 0);
                    WriteTag(hdlr, isVideo ? "vide" : "soun");
                    WriteZeros(hdlr, 12);
                    byte[] name = Encoding.ASCII.GetBytes(isVideo ? "VideoHandler\0" : "SoundHandler\0");
                    hdlr.Write(name, 0, name.Length);
                });
                WriteBox(mdia, "minf", minf => {
                    if (isVideo) {
                        WriteFullBox(minf, "vmhd", 0, 1, vmhd => WriteZeros(vmhd, 8));
                    } else {
                        WriteFullBox(minf, "smhd", 0, 0, smhd => WriteZeros(smhd, 4));
                    }
                    WriteBox(minf, "dinf", dinf => {
                        WriteFullBox(dinf, "dref", 0, 0, dref => {
                            WriteU32(dref, 1);
                            WriteFullBox(dref, "url ", 0, 1, _ => { });
                        });
                    });
                    WriteBox(minf, "stbl", stbl => {
                        WriteFullBox(stbl, "stsd", 0, 0, stsd => {
                            WriteU32(stsd, 1);
                            stsd.Write(track.SampleEntryBytes, 0, track.SampleEntryBytes.Length);
                        });
                        WriteFullBox(stbl, "stts", 0, 0, stts => WriteU32(stts, 0));
                        WriteFullBox(stbl, "stsc", 0, 0, stsc => WriteU32(stsc, 0));
                        WriteFullBox(stbl, "stsz", 0, 0, stsz => { WriteU32(stsz, 0); WriteU32(stsz, 0); });
                        WriteFullBox(stbl, "stco", 0, 0, stco => WriteU32(stco, 0));
                    });
                });
            });
        });
    }

    private static void WriteTrex(Stream mvex, uint trackId) =>
        WriteFullBox(mvex, "trex", 0, 0, trex => {
            WriteU32(trex, trackId);
            WriteU32(trex, 1);
            WriteU32(trex, 0);
            WriteU32(trex, 0);
            WriteU32(trex, 0);
        });

    private static void WriteBox(Stream parent, string type, Action<Stream> writePayload)
    {
        long start = parent.Position;
        WriteU32(parent, 0);
        WriteTag(parent, type);
        writePayload(parent);
        long end = parent.Position;
        parent.Position = start;
        WriteU32(parent, (uint)(end - start));
        parent.Position = end;
    }

    private static void WriteFullBox(Stream parent, string type, byte version, uint flags, Action<Stream> writePayload) =>
        WriteBox(parent, type, payload => {
            uint vf = ((uint)version << 24) | (flags & 0x00FFFFFFu);
            WriteU32(payload, vf);
            writePayload(payload);
        });

    private static void WriteTag(Stream s, string fourCc)
    {
        Span<byte> buf = stackalloc byte[4];
        Encoding.ASCII.GetBytes(fourCc.AsSpan(0, 4), buf);
        s.Write(buf);
    }

    private static void WriteU16(Stream s, ushort v)
    {
        Span<byte> b = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteU32(Stream s, uint v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteI32(Stream s, int v)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteU64(Stream s, ulong v)
    {
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(b, v);
        s.Write(b);
    }

    private static void WriteZeros(Stream s, int count)
    {
        Span<byte> zeros = stackalloc byte[32];
        zeros.Clear();
        while (count > 0) {
            int chunk = Math.Min(count, zeros.Length);
            s.Write(zeros[..chunk]);
            count -= chunk;
        }
    }

    private static void WriteIdentityMatrix(Stream s)
    {
        WriteU32(s, 0x00010000); WriteU32(s, 0); WriteU32(s, 0);
        WriteU32(s, 0); WriteU32(s, 0x00010000); WriteU32(s, 0);
        WriteU32(s, 0); WriteU32(s, 0); WriteU32(s, 0x40000000);
    }
}

internal readonly record struct H264SliceInfo(
    bool HasSlice,
    bool IsIdr,
    int NalRefIdc,
    int PocLsb,
    int MaxPocLsb,
    bool FrameMbsOnly,
    int PicOrderCntType);

internal sealed class H264ParameterStore
{
    public Dictionary<int, H264SpsInfo> Sps { get; }
    public Dictionary<int, int> PpsToSps { get; }

    public H264ParameterStore(IReadOnlyDictionary<int, H264SpsInfo> initialSps, IReadOnlyDictionary<int, int> initialPps)
    {
        Sps = new Dictionary<int, H264SpsInfo>(initialSps);
        PpsToSps = new Dictionary<int, int>(initialPps);
    }
}

internal static class H264PocParser
{
    public static void ParseAvcC(ReadOnlySpan<byte> avcC, Dictionary<int, H264SpsInfo> spsMap, Dictionary<int, int> ppsMap)
    {
        if (avcC.Length < 7) return;
        int pos = 5;
        int numSps = avcC[pos++] & 0x1F;
        for (int i = 0; i < numSps && pos + 2 <= avcC.Length; i++) {
            int len = BinaryPrimitives.ReadUInt16BigEndian(avcC.Slice(pos, 2));
            pos += 2;
            if (len > 0 && pos + len <= avcC.Length) {
                H264SpsInfo? parsed = ParseSps(avcC.Slice(pos, len));
                if (parsed is not null) spsMap[parsed.Id] = parsed;
            }
            pos += len;
        }
        if (pos >= avcC.Length) return;
        int numPps = avcC[pos++];
        for (int i = 0; i < numPps && pos + 2 <= avcC.Length; i++) {
            int len = BinaryPrimitives.ReadUInt16BigEndian(avcC.Slice(pos, 2));
            pos += 2;
            if (len > 0 && pos + len <= avcC.Length) {
                (int ppsId, int spsId)? pps = ParsePps(avcC.Slice(pos, len));
                if (pps is not null) ppsMap[pps.Value.ppsId] = pps.Value.spsId;
            }
            pos += len;
        }
    }

    public static H264SliceInfo ParseSampleSlice(ReadOnlySpan<byte> avccSample, int nalLengthSize, H264ParameterStore store)
    {
        if (nalLengthSize is < 1 or > 4) return default;
        int pos = 0;
        while (pos + nalLengthSize <= avccSample.Length) {
            int nalSize = 0;
            for (int b = 0; b < nalLengthSize; b++)
                nalSize = (nalSize << 8) | avccSample[pos + b];
            pos += nalLengthSize;
            if (nalSize <= 0 || pos + nalSize > avccSample.Length) break;

            ReadOnlySpan<byte> nal = avccSample.Slice(pos, nalSize);
            pos += nalSize;

            byte header = nal[0];
            int nalRefIdc = (header >> 5) & 0x03;
            int nalType = header & 0x1F;

            if (nalType == 7) {
                H264SpsInfo? sps = ParseSps(nal);
                if (sps is not null) store.Sps[sps.Id] = sps;
                continue;
            }
            if (nalType == 8) {
                (int ppsId, int spsId)? pps = ParsePps(nal);
                if (pps is not null) store.PpsToSps[pps.Value.ppsId] = pps.Value.spsId;
                continue;
            }
            if (nalType is 1 or 5) {
                if (nal.Length < 2) return default;
                int rbspMax = Math.Min(nal.Length - 1, 64);
                Span<byte> rbsp = stackalloc byte[64];
                int rbspLen = UnescapeRbsp(nal.Slice(1, rbspMax), rbsp);
                var reader = new H264BitReader(rbsp[..rbspLen]);

                _ = reader.ReadUE(); // first_mb_in_slice
                _ = reader.ReadUE(); // slice_type
                int ppsId = reader.ReadUE();

                if (!store.PpsToSps.TryGetValue(ppsId, out int spsId))
                    spsId = store.Sps.Keys.FirstOrDefault();
                if (!store.Sps.TryGetValue(spsId, out H264SpsInfo? sps))
                    return default;

                if (sps.SeparateColourPlane)
                    _ = reader.ReadBits(2);

                _ = reader.ReadBits(sps.FrameNumBits); // frame_num

                if (!sps.FrameMbsOnly) {
                    int fieldPicFlag = reader.ReadBit();
                    if (fieldPicFlag == 1)
                        _ = reader.ReadBit(); // bottom_field_flag
                }

                bool isIdr = nalType == 5;
                if (isIdr)
                    _ = reader.ReadUE(); // idr_pic_id

                int pocLsb = 0;
                int maxPocLsb = 1;
                if (sps.PicOrderCntType == 0) {
                    pocLsb = reader.ReadBits(sps.PocLsbBits);
                    maxPocLsb = 1 << sps.PocLsbBits;
                }
                if (reader.Overflowed) return default;

                return new H264SliceInfo(
                    HasSlice: true,
                    IsIdr: isIdr,
                    NalRefIdc: nalRefIdc,
                    PocLsb: pocLsb,
                    MaxPocLsb: maxPocLsb,
                    FrameMbsOnly: sps.FrameMbsOnly,
                    PicOrderCntType: sps.PicOrderCntType);
            }
        }
        return default;
    }

    public static H264SpsInfo? ParseSps(ReadOnlySpan<byte> nal)
    {
        if (nal.Length < 4 || (nal[0] & 0x1F) != 7) return null;
        byte[] rbsp = new byte[nal.Length - 1];
        int len = UnescapeRbsp(nal[1..], rbsp);
        var reader = new H264BitReader(rbsp.AsSpan(0, len));

        int profileIdc = reader.ReadBits(8);
        _ = reader.ReadBits(8); // constraints + reserved
        _ = reader.ReadBits(8); // level_idc
        int spsId = reader.ReadUE();

        int chromaFormatIdc = 1;
        bool separateColourPlane = false;
        if (profileIdc is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135) {
            chromaFormatIdc = reader.ReadUE();
            if (chromaFormatIdc == 3)
                separateColourPlane = reader.ReadBit() == 1;
            _ = reader.ReadUE(); // bit_depth_luma_minus8
            _ = reader.ReadUE(); // bit_depth_chroma_minus8
            _ = reader.ReadBit(); // qpprime_y_zero_transform_bypass_flag
            if (reader.ReadBit() == 1) { // seq_scaling_matrix_present_flag
                int count = chromaFormatIdc != 3 ? 8 : 12;
                for (int i = 0; i < count; i++) {
                    if (reader.ReadBit() == 1)
                        SkipScalingList(ref reader, i < 6 ? 16 : 64);
                }
            }
        }

        int log2MaxFrameNumMinus4 = reader.ReadUE();
        int pocType = reader.ReadUE();
        int pocLsbBits = 4;
        if (pocType == 0) {
            int log2MaxPocLsbMinus4 = reader.ReadUE();
            pocLsbBits = Math.Clamp(log2MaxPocLsbMinus4 + 4, 4, 16);
        } else if (pocType == 1) {
            _ = reader.ReadBit(); // delta_pic_order_always_zero_flag
            _ = reader.ReadSE(); // offset_for_non_ref_pic
            _ = reader.ReadSE(); // offset_for_top_to_bottom_field
            int cycleLen = reader.ReadUE();
            for (int i = 0; i < cycleLen && !reader.Overflowed; i++)
                _ = reader.ReadSE();
        }
        _ = reader.ReadUE(); // max_num_ref_frames
        _ = reader.ReadBit(); // gaps_in_frame_num_value_allowed_flag
        _ = reader.ReadUE(); // pic_width_in_mbs_minus1
        _ = reader.ReadUE(); // pic_height_in_map_units_minus1
        bool frameMbsOnly = reader.ReadBit() == 1;

        if (reader.Overflowed) return null;
        return new H264SpsInfo(
            Id: spsId,
            ProfileIdc: profileIdc,
            FrameNumBits: Math.Clamp(log2MaxFrameNumMinus4 + 4, 4, 16),
            PicOrderCntType: pocType,
            PocLsbBits: pocLsbBits,
            FrameMbsOnly: frameMbsOnly,
            SeparateColourPlane: separateColourPlane);
    }

    public static (int PpsId, int SpsId)? ParsePps(ReadOnlySpan<byte> nal)
    {
        if (nal.Length < 2 || (nal[0] & 0x1F) != 8) return null;
        Span<byte> rbsp = stackalloc byte[Math.Min(nal.Length - 1, 32)];
        int len = UnescapeRbsp(nal.Slice(1, Math.Min(nal.Length - 1, 32)), rbsp);
        var reader = new H264BitReader(rbsp[..len]);
        int ppsId = reader.ReadUE();
        int spsId = reader.ReadUE();
        return reader.Overflowed ? null : (ppsId, spsId);
    }

    public static int UnescapeRbsp(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        int outPos = 0;
        int i = 0;
        while (i < src.Length && outPos < dst.Length) {
            if (i + 2 < src.Length && src[i] == 0 && src[i + 1] == 0 && src[i + 2] == 3) {
                dst[outPos++] = 0;
                if (outPos < dst.Length) dst[outPos++] = 0;
                i += 3;
                continue;
            }
            dst[outPos++] = src[i++];
        }
        return outPos;
    }

    private static void SkipScalingList(ref H264BitReader reader, int size)
    {
        int lastScale = 8, nextScale = 8;
        for (int j = 0; j < size && !reader.Overflowed; j++) {
            if (nextScale != 0) {
                int delta = reader.ReadSE();
                nextScale = (lastScale + delta + 256) % 256;
            }
            lastScale = nextScale == 0 ? lastScale : nextScale;
        }
    }

    private ref struct H264BitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data = data;
        private int bitPos = 0;
        public bool Overflowed { get; private set; }

        public int ReadBit()
        {
            int byteIdx = bitPos >> 3;
            if (byteIdx >= data.Length) {
                Overflowed = true;
                return 0;
            }
            int bit = (data[byteIdx] >> (7 - (bitPos & 7))) & 1;
            bitPos++;
            return bit;
        }

        public int ReadBits(int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++)
                v = (v << 1) | ReadBit();
            return v;
        }

        public int ReadUE()
        {
            int zeros = 0;
            while (!Overflowed && ReadBit() == 0) {
                zeros++;
                if (zeros > 30) { Overflowed = true; return 0; }
            }
            if (Overflowed) return 0;
            int suffix = zeros > 0 ? ReadBits(zeros) : 0;
            return (1 << zeros) - 1 + suffix;
        }

        public int ReadSE()
        {
            int codeNum = ReadUE();
            int mag = (codeNum + 1) >> 1;
            return (codeNum & 1) == 1 ? mag : -mag;
        }
    }
}
