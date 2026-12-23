using System.Buffers.Binary;

namespace CourseDownloader.Core;

/// <summary>
/// Emenda MP4 comuns (um vídeo H.264 e um áudio AAC) copiando os bytes e refazendo só as tabelas do arquivo. O FFmpeg
/// trata quadro a quadro, o que em um curso de muitas horas leva vários minutos; aqui o limite é o disco.
/// </summary>
internal static class Mp4Joiner
{
    private const uint MovieScale = 1000;
    private const int MaxHeader = 256 * 1024 * 1024;

    /// <summary>False, sem deixar arquivo, quando alguma aula foge do formato simples: quem chama usa o FFmpeg.</summary>
    public static async Task<bool> TryJoinAsync(IReadOnlyList<string> files, string output, CancellationToken token, Action<long, long>? progress = null)
    {
        List<Source> sources;
        ReadOnlyMemory<byte> header;
        long total;
        try
        {
            sources = files.Select(Source.Read).ToList();
            var first = sources[0];
            if (sources.Any(s => !s.Matches(first))) return false;
            // Um decodificador guarda os últimos parâmetros recebidos: se uma aula difere, todas repetem os seus nos quadros-chave.
            if (sources.Any(s => !s.Video.Decoder.AsSpan().SequenceEqual(first.Video.Decoder)))
                foreach (var source in sources) source.Prefix = source.Video.ParameterSets();
            total = sources.Sum(s => s.Size);
            header = Header(sources, total);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException or IndexOutOfRangeException) { return false; }

        try
        {
            await using var target = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 20, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await target.WriteAsync(header, token).ConfigureAwait(false);
            long written = 0;
            var buffer = new byte[4 << 20];
            foreach (var source in sources)
                written = await source.CopyAsync(target, buffer, written, done => progress?.Invoke(done, total), token).ConfigureAwait(false);
            await target.FlushAsync(token).ConfigureAwait(false);
            if (written == total && target.Length == header.Length + total) return true;
        }
        catch (EndOfStreamException) { }
        catch { File.Delete(output); throw; }
        File.Delete(output);
        return false;
    }

    // ---- Tempos: cada aula começa no mesmo instante nas duas faixas, mesmo que uma delas acabe um pouco antes.

    private static ReadOnlyMemory<byte> Header(List<Source> sources, long total)
    {
        // A primeira aula fica como na origem; as outras se ajustam ao atraso dela.
        var (video, audio) = (sources[0].Video, sources[0].Audio);
        double videoScale = video.Scale, audioScale = audio.Scale, start = 0;
        long videoEnd = 0, audioEnd = 0, shown = 0;
        foreach (var source in sources)
        {
            // Os quadros iniciais de cada faixa (reordenação do vídeo, preparo do AAC) não podem cair sobre a aula anterior.
            var (v, a) = (source.Video, source.Audio);
            start = Math.Max(start, Math.Max((videoEnd - video.MediaStart + v.MediaStart) / videoScale + video.Delay - v.Delay,
                (audioEnd - audio.MediaStart + a.MediaStart) / audioScale + audio.Delay - a.Delay));
            v.Base = Math.Max(videoEnd, (long)Math.Round((start + v.Delay - video.Delay) * videoScale) + video.MediaStart - v.MediaStart);
            a.Base = Math.Max(audioEnd, (long)Math.Round((start + a.Delay - audio.Delay) * audioScale) + audio.MediaStart - a.MediaStart);
            videoEnd = v.Base + v.Duration;
            audioEnd = a.Base + a.Duration;
            shown = videoEnd + v.MediaStart - video.MediaStart;
            start = shown / videoScale + video.Delay;
        }

        var w = new Writer();
        w.Box("ftyp", () => { w.Ascii("isom"); w.U32(0x200); w.Ascii("isomiso2avc1mp41"); });
        List<int> tables = [];
        w.Box("moov", () =>
        {
            w.Box("mvhd", () =>
            {
                w.U32(0x01000000); w.U64(0); w.U64(0); w.U32(MovieScale);
                w.U64(Math.Max(Milliseconds(shown, videoScale) + Milliseconds(video.Delay, 1), Milliseconds(audioEnd - audio.MediaStart, audioScale) + Milliseconds(audio.Delay, 1)));
                w.U32(0x00010000); w.U16(0x0100); w.Zero(10); Matrix(w); w.Zero(24); w.U32(3);
            });
            TrackBox(w, sources, s => s.Video, 1, videoEnd, shown, tables);
            TrackBox(w, sources, s => s.Audio, 2, audioEnd, audioEnd - audio.MediaStart, tables);
        });
        w.U32(1); w.Ascii("mdat"); w.U64((ulong)(total + 16));
        // O índice vem antes dos dados: com o tamanho dele conhecido, os deslocamentos são corrigidos no lugar.
        var bytes = w.Bytes;
        foreach (var table in tables)
            for (var i = 0; i < U32(bytes.Span, table + 4); i++)
            {
                var slot = bytes.Span[(table + 8 + i * 8)..];
                BinaryPrimitives.WriteUInt64BigEndian(slot, BinaryPrimitives.ReadUInt64BigEndian(slot) + (ulong)bytes.Length);
            }
        return bytes;
    }

    private static ulong Milliseconds(double units, double scale) => (ulong)Math.Max(0, Math.Ceiling(units / scale * MovieScale));

    private static void TrackBox(Writer w, List<Source> sources, Func<Source, Track> select, uint id, long end, long units, List<int> tables) => w.Box("trak", () =>
    {
        var tracks = sources.Select(select).ToList();
        var first = tracks[0];
        var (shown, delay) = (Milliseconds(units, first.Scale), Milliseconds(first.Delay, 1));
        w.Box("tkhd", () =>
        {
            w.U32(0x01000003); w.U64(0); w.U64(0); w.U32(id); w.U32(0); w.U64(shown + delay); w.Zero(8);
            w.U16(0); w.U16(first.IsVideo ? 0 : 1); w.U16(first.IsVideo ? 0 : 0x0100); w.U16(0); Matrix(w); w.U32(first.Width); w.U32(first.Height);
        });
        w.Box("edts", () => w.Box("elst", () =>
        {
            w.U32(0x01000000); w.U32(delay > 0 ? 2u : 1);
            if (delay > 0) { w.U64(delay); w.U64(ulong.MaxValue); w.U32(0x00010000); }
            w.U64(shown); w.U64((ulong)first.MediaStart); w.U32(0x00010000);
        }));
        w.Box("mdia", () =>
        {
            w.Box("mdhd", () => { w.U32(0x01000000); w.U64(0); w.U64(0); w.U32(first.Scale); w.U64((ulong)end); w.U16(first.Language); w.U16(0); });
            w.Box("hdlr", () => { w.U32(0); w.U32(0); w.Ascii(first.IsVideo ? "vide" : "soun"); w.Zero(12); w.Ascii(first.IsVideo ? "VideoHandler\0" : "SoundHandler\0"); });
            w.Box("minf", () =>
            {
                if (first.IsVideo) w.Box("vmhd", () => { w.U32(1); w.Zero(8); }); else w.Box("smhd", () => w.Zero(8));
                w.Box("dinf", () => w.Box("dref", () => { w.U32(0); w.U32(1); w.Box("url ", () => w.U32(1)); }));
                w.Box("stbl", () => Samples(w, sources, tracks, tables));
            });
        });
    });

    private static void Samples(Writer w, List<Source> sources, List<Track> tracks, List<int> tables)
    {
        w.Box("stsd", () => { w.U32(0); w.U32(1); w.Raw(tracks[0].Entry); });

        var times = new Runs();
        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            var gap = i + 1 < tracks.Count ? tracks[i + 1].Base - track.Base - track.Duration : 0;
            for (var r = 0; r < track.Times.Count; r++)
            {
                var (count, delta) = track.Times[r];
                var last = r == track.Times.Count - 1;
                if (last && gap > 0) { times.Add(count - 1, delta); times.Add(1, checked((uint)(delta + gap))); }
                else times.Add(count, delta);
            }
        }
        w.Box("stts", () => { w.U32(0); times.Write(w); });

        if (tracks.Any(t => t.Offsets.Count > 0))
        {
            var offsets = new Runs();
            foreach (var track in tracks)
                if (track.Offsets.Count == 0) offsets.Add((uint)track.Count, 0);
                else foreach (var (count, value) in track.Offsets) offsets.Add(count, value);
            w.Box("ctts", () => { w.U32(offsets.Items.Any(o => (int)o.Value < 0) ? 0x01000000u : 0); offsets.Write(w); });
        }

        if (tracks.Any(t => t.Sync != null))
            w.Box("stss", () =>
            {
                w.U32(0); w.U32((uint)tracks.Sum(t => t.Sync?.Length ?? t.Count));
                uint before = 0;
                foreach (var track in tracks)
                {
                    if (track.Sync != null) foreach (var sample in track.Sync) w.U32(before + sample);
                    else for (uint n = 1; n <= track.Count; n++) w.U32(before + n);
                    before += (uint)track.Count;
                }
            });

        w.Box("stsc", () =>
        {
            w.U32(0);
            var runs = new List<(uint Chunk, uint Samples)>();
            uint chunk = 1;
            foreach (var track in tracks)
                foreach (var part in track.Chunks)
                {
                    if (runs.Count == 0 || runs[^1].Samples != part.Samples) runs.Add((chunk, (uint)part.Samples));
                    chunk++;
                }
            w.U32((uint)runs.Count);
            foreach (var (at, samples) in runs) { w.U32(at); w.U32(samples); w.U32(1); }
        });

        w.Box("stsz", () =>
        {
            w.U32(0); w.U32(0); w.U32((uint)tracks.Sum(t => t.Count));
            for (var i = 0; i < tracks.Count; i++)
            {
                var extra = tracks[i].IsVideo ? sources[i].Prefix.Length : 0;
                for (var n = 0; n < tracks[i].Count; n++) w.U32((uint)(tracks[i].Sizes[n] + (extra > 0 && tracks[i].IsSync(n) ? extra : 0)));
            }
        });

        w.Box("co64", () =>
        {
            tables.Add(w.Position);
            w.U32(0); w.U32((uint)tracks.Sum(t => t.Chunks.Count));
            long start = 0;
            for (var i = 0; i < tracks.Count; i++)
            {
                foreach (var chunk in tracks[i].Chunks) w.U64((ulong)(start + chunk.Target));
                start += sources[i].Size;
            }
        });
    }

    private static void Matrix(Writer w) { foreach (var value in new uint[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x40000000 }) w.U32(value); }

    private sealed class Writer
    {
        private readonly MemoryStream stream = new();
        public void Raw(ReadOnlySpan<byte> bytes) => stream.Write(bytes);
        public void Zero(int count) { for (var i = 0; i < count; i++) stream.WriteByte(0); }
        public void Ascii(string text) { foreach (var c in text) stream.WriteByte((byte)c); }
        public void U16(int value) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)value); stream.Write(b); }
        public void U32(uint value) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, value); stream.Write(b); }
        public void U64(ulong value) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, value); stream.Write(b); }
        public int Position => (int)stream.Length;
        public Memory<byte> Bytes => stream.GetBuffer().AsMemory(0, Position);
        public void Box(string type, Action body)
        {
            var at = Position;
            U32(0); Ascii(type);
            body();
            BinaryPrimitives.WriteUInt32BigEndian(Bytes.Span[at..], (uint)(Position - at));
        }
    }

    private sealed class Runs
    {
        public List<(uint Count, uint Value)> Items { get; } = [];
        public void Add(uint count, uint value)
        {
            if (count == 0) return;
            if (Items.Count > 0 && Items[^1].Value == value) Items[^1] = (Items[^1].Count + count, value);
            else Items.Add((count, value));
        }
        public void Write(Writer w) { w.U32((uint)Items.Count); foreach (var (count, value) in Items) { w.U32(count); w.U32(value); } }
    }

    private readonly record struct Chunk(long Offset, long Target, int First, int Samples);

    // ---- Leitura

    private sealed class Track
    {
        public bool IsVideo;
        public uint Scale, Width, Height;
        public ushort Language;
        public byte[] Entry = [], Decoder = [];
        public List<(uint Count, uint Value)> Times = [], Offsets = [];
        public uint[]? Sync;
        public uint[] Sizes = [];
        public List<Chunk> Chunks = [];
        /// <summary>Início da apresentação dentro da mídia e atraso (segundos) antes dela, da lista de edição.</summary>
        public long MediaStart, Duration, Base;
        public double Delay;
        private System.Collections.BitArray? sync;
        public int Count => Sizes.Length;
        public bool IsSync(int index)
        {
            if (Sync == null) return true;
            if (sync == null) { sync = new(Count); foreach (var sample in Sync) sync[(int)sample - 1] = true; }
            return sync[index];
        }

        /// <summary>SPS e PPS do avcC como unidades com tamanho de 4 bytes, prontas para entrar em um quadro.</summary>
        public byte[] ParameterSets()
        {
            var writer = new Writer();
            var at = 5;
            for (var kind = 0; kind < 2; kind++)
            {
                var count = kind == 0 ? Decoder[at++] & 0x1F : Decoder[at++];
                if (count == 0) throw new FormatException();
                for (; count > 0; count--)
                {
                    var length = BinaryPrimitives.ReadUInt16BigEndian(Decoder.AsSpan(at));
                    writer.U32(length); writer.Raw(Decoder.AsSpan(at + 2, length));
                    at += 2 + length;
                }
            }
            return writer.Bytes.ToArray();
        }

        public static Track? Read(ReadOnlySpan<byte> trak, uint movieScale)
        {
            var media = Find(trak, "mdia");
            var handler = Find(media, "hdlr");
            var kind = handler.Length >= 12 ? System.Text.Encoding.ASCII.GetString(handler.Slice(8, 4)) : "";
            if (kind is not ("vide" or "soun")) return null;
            var track = new Track { IsVideo = kind == "vide" };
            var times = Find(media, "mdhd");
            var wide = times[0] == 1;
            track.Scale = U32(times, wide ? 20 : 12);
            track.Language = BinaryPrimitives.ReadUInt16BigEndian(times[(wide ? 32 : 20)..]);
            if (track.Scale == 0 || movieScale == 0) throw new FormatException();
            var head = Find(trak, "tkhd");
            track.Width = U32(head, head.Length - 8); track.Height = U32(head, head.Length - 4);
            // Rotação ou recorte: deixa para o FFmpeg.
            var matrix = head.Slice(head.Length - 44, 36);
            if (track.IsVideo && (U32(matrix, 0) != 0x10000 || U32(matrix, 4) != 0 || U32(matrix, 12) != 0 || U32(matrix, 16) != 0x10000)) throw new FormatException();

            var table = Find(Find(media, "minf"), "stbl");
            var description = Find(table, "stsd");
            if (U32(description, 4) != 1) throw new FormatException();
            track.Entry = description.Slice(8, checked((int)U32(description, 8))).ToArray();
            var format = System.Text.Encoding.ASCII.GetString(track.Entry, 4, 4);
            if (format != (track.IsVideo ? "avc1" : "mp4a")) throw new FormatException();
            if (track.IsVideo)
            {
                track.Decoder = Find(track.Entry.AsSpan(86), "avcC").ToArray();
                if (track.Decoder.Length < 7 || (track.Decoder[4] & 3) != 3) throw new FormatException();
            }
            else track.Decoder = AudioConfig(Find(track.Entry.AsSpan(36), "esds"));

            track.Times = Pairs(Find(table, "stts"));
            track.Offsets = Has(table, "ctts") ? Pairs(Find(table, "ctts")) : [];
            var sizes = Find(table, "stsz");
            var fixedSize = U32(sizes, 4);
            track.Sizes = new uint[checked((int)U32(sizes, 8))];
            for (var i = 0; i < track.Sizes.Length; i++) track.Sizes[i] = fixedSize != 0 ? fixedSize : U32(sizes, 12 + i * 4);
            if (Has(table, "stss"))
            {
                var sync = Find(table, "stss");
                track.Sync = new uint[checked((int)U32(sync, 4))];
                for (var i = 0; i < track.Sync.Length; i++) track.Sync[i] = U32(sync, 8 + i * 4);
            }
            if (track.Count == 0 || track.Times.Sum(t => (long)t.Count) != track.Count || track.Offsets.Count > 0 && track.Offsets.Sum(t => (long)t.Count) != track.Count) throw new FormatException();
            track.Duration = track.Times.Sum(t => (long)t.Count * t.Value);
            track.ReadChunks(table);
            track.ReadEdits(trak, movieScale);
            return track;
        }

        private void ReadChunks(ReadOnlySpan<byte> table)
        {
            var wide = Has(table, "co64");
            var offsets = Find(table, wide ? "co64" : "stco");
            var groups = Find(table, "stsc");
            int count = checked((int)U32(offsets, 4)), groupCount = checked((int)U32(groups, 4)), sample = 0;
            for (var g = 0; g < groupCount; g++)
            {
                int from = checked((int)U32(groups, 8 + g * 12)), samples = checked((int)U32(groups, 12 + g * 12));
                var to = g + 1 < groupCount ? checked((int)U32(groups, 20 + g * 12)) : count + 1;
                if (from != Chunks.Count + 1 || to > count + 1 || U32(groups, 16 + g * 12) != 1) throw new FormatException();
                for (var c = from; c < to; c++)
                {
                    var offset = wide ? checked((long)BinaryPrimitives.ReadUInt64BigEndian(offsets[(8 + (c - 1) * 8)..])) : U32(offsets, 8 + (c - 1) * 4);
                    Chunks.Add(new(offset, 0, sample, samples));
                    sample += samples;
                }
            }
            if (sample != Count || Chunks.Count != count) throw new FormatException();
        }

        private void ReadEdits(ReadOnlySpan<byte> trak, uint movieScale)
        {
            if (!Has(trak, "edts")) return;
            var list = Find(Find(trak, "edts"), "elst");
            var wide = list[0] == 1;
            var count = U32(list, 4);
            var at = 8;
            for (uint i = 0; i < count; i++)
            {
                var length = wide ? checked((long)BinaryPrimitives.ReadUInt64BigEndian(list[at..])) : U32(list, at);
                var from = wide ? BinaryPrimitives.ReadInt64BigEndian(list[(at + 8)..]) : BinaryPrimitives.ReadInt32BigEndian(list[(at + 4)..]);
                var rate = U32(list, at + (wide ? 16 : 8));
                at += wide ? 20 : 12;
                if (rate != 0x10000) throw new FormatException();
                if (from == -1 && i == 0 && count == 2) { Delay = (double)length / movieScale; continue; }
                // Só uma edição que toca a faixa até o fim; cortes no meio ficam com o FFmpeg.
                if (i != count - 1 || from < 0 || length != 0 && (double)length / movieScale < (double)(Duration - from) / Scale - 0.1) throw new FormatException();
                MediaStart = from;
            }
        }

        // A taxa de bits do esds varia de aula para aula; só o AudioSpecificConfig precisa ser igual.
        private static byte[] AudioConfig(ReadOnlySpan<byte> esds)
        {
            var at = 4;
            while (at < esds.Length)
            {
                var tag = esds[at++];
                var length = 0;
                byte part;
                do { part = esds[at++]; length = length << 7 | part & 0x7F; } while ((part & 0x80) != 0);
                if (tag == 3) { var flags = esds[at + 2]; if ((flags & 0xE0) != 0) break; at += 3; }
                else if (tag == 4) { if (esds[at] != 0x40) break; at += 13; }
                else if (tag == 5) return esds.Slice(at, length).ToArray();
                else at += length;
            }
            throw new FormatException();
        }

        private static List<(uint, uint)> Pairs(ReadOnlySpan<byte> box)
        {
            var list = new List<(uint, uint)>(checked((int)U32(box, 4)));
            for (var i = 0; i < list.Capacity; i++) list.Add((U32(box, 8 + i * 8), U32(box, 12 + i * 8)));
            return list;
        }
    }

    private sealed class Source
    {
        private string path = "";
        // Pedaços das duas faixas na ordem do arquivo: índice do vídeo, ou o complemento do índice do áudio.
        private int[] order = [];
        private byte[] prefix = [];
        public Track Video = null!, Audio = null!;
        public long Size { get; private set; }

        public byte[] Prefix { get => prefix; set { prefix = value; Arrange(); } }

        public bool Matches(Source other) => Video.Scale == other.Video.Scale && Audio.Scale == other.Audio.Scale && Video.Width == other.Video.Width && Video.Height == other.Video.Height
            && Audio.Decoder.AsSpan().SequenceEqual(other.Audio.Decoder);

        public static Source Read(string path)
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[]? moov = null;
            var head = new byte[16];
            while (file.Position + 8 <= file.Length)
            {
                var at = file.Position;
                file.ReadExactly(head, 0, 8);
                long size = U32(head, 0);
                var skip = 8;
                if (size == 1) { file.ReadExactly(head, 8, 8); size = BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)); skip = 16; }
                else if (size == 0) size = file.Length - at;
                if (size < skip || size > file.Length - at) throw new FormatException();
                var type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
                if (type == "moof") throw new FormatException();
                if (type == "moov")
                {
                    if (size - skip > MaxHeader) throw new FormatException();
                    moov = new byte[size - skip];
                    file.ReadExactly(moov);
                }
                file.Position = at + size;
            }
            if (moov == null || Has(moov, "mvex")) throw new FormatException();
            var movie = Find(moov, "mvhd");
            var scale = U32(movie, movie[0] == 1 ? 20 : 12);
            var source = new Source { path = path };
            ReadOnlySpan<byte> rest = moov;
            while (Next(ref rest, out var type, out var body))
            {
                if (type != "trak" || Track.Read(body, scale) is not { } track) continue;
                if (track.IsVideo) source.Video ??= track; else source.Audio ??= track;
            }
            if (source.Video == null || source.Audio == null) throw new FormatException();
            long[] offsets = [.. source.Video.Chunks.Select(c => c.Offset), .. source.Audio.Chunks.Select(c => c.Offset)];
            source.order = [.. Enumerable.Range(0, source.Video.Chunks.Count), .. Enumerable.Range(0, source.Audio.Chunks.Count).Select(i => ~i)];
            Array.Sort(offsets, source.order);
            source.Arrange();
            return source;
        }

        private void Arrange()
        {
            long at = 0;
            foreach (var item in order)
            {
                var track = item >= 0 ? Video : Audio;
                var index = item >= 0 ? item : ~item;
                var chunk = track.Chunks[index] = track.Chunks[index] with { Target = at };
                for (var i = chunk.First; i < chunk.First + chunk.Samples; i++)
                    at += track.Sizes[i] + (track.IsVideo && prefix.Length > 0 && track.IsSync(i) ? prefix.Length : 0);
            }
            Size = at;
        }

        public async Task<long> CopyAsync(Stream target, byte[] buffer, long written, Action<long> progress, CancellationToken token)
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 0, FileOptions.Asynchronous | FileOptions.SequentialScan);
            // Trechos vizinhos na origem saem em uma só cópia.
            long from = 0, length = 0;
            async Task Flush()
            {
                if (length == 0) return;
                file.Position = from;
                while (length > 0)
                {
                    var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length)), token).ConfigureAwait(false);
                    if (read == 0) throw new EndOfStreamException();
                    await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    length -= read; written += read;
                    progress(written);
                }
            }
            async Task Queue(long offset, long size)
            {
                if (from + length != offset) { await Flush().ConfigureAwait(false); from = offset; }
                length += size;
            }
            var start = new byte[5];
            foreach (var item in order)
            {
                var track = item >= 0 ? Video : Audio;
                var chunk = track.Chunks[item >= 0 ? item : ~item];
                var offset = chunk.Offset;
                for (var i = chunk.First; i < chunk.First + chunk.Samples; i++)
                {
                    long size = track.Sizes[i];
                    if (track.IsVideo && prefix.Length > 0 && track.IsSync(i))
                    {
                        // O delimitador de quadro, quando existe, continua sendo a primeira unidade.
                        await Flush().ConfigureAwait(false);
                        long delimiter = 0;
                        if (size > 5)
                        {
                            file.Position = offset;
                            await file.ReadExactlyAsync(start, token).ConfigureAwait(false);
                            if ((start[4] & 0x1F) == 9 && U32(start, 0) + 4L <= size) delimiter = U32(start, 0) + 4L;
                        }
                        await Queue(offset, delimiter).ConfigureAwait(false);
                        await Flush().ConfigureAwait(false);
                        await target.WriteAsync(prefix, token).ConfigureAwait(false);
                        written += prefix.Length;
                        offset += delimiter; size -= delimiter;
                    }
                    await Queue(offset, size).ConfigureAwait(false);
                    offset += size;
                }
            }
            await Flush().ConfigureAwait(false);
            return written;
        }
    }

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    private static bool Has(ReadOnlySpan<byte> boxes, string wanted)
    {
        while (Next(ref boxes, out var type, out _)) if (type == wanted) return true;
        return false;
    }

    private static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> boxes, string wanted)
    {
        while (Next(ref boxes, out var type, out var body)) if (type == wanted) return body;
        throw new FormatException();
    }

    private static bool Next(scoped ref ReadOnlySpan<byte> boxes, out string type, out ReadOnlySpan<byte> body)
    {
        type = ""; body = default;
        if (boxes.Length < 8) return false;
        var size = U32(boxes, 0);
        if (size < 8 || size > boxes.Length) return false;
        type = System.Text.Encoding.ASCII.GetString(boxes.Slice(4, 4));
        body = boxes[8..(int)size];
        boxes = boxes[(int)size..];
        return true;
    }
}
