using System;
using System.Collections.Generic;
using System.Globalization;

namespace BraindanceExpansion
{
    // Only this boundary knows the seven historical on-disk layouts.
    internal static class TapeCodec
    {
        // Versions 1-4 implicitly have no rental implant. Retain their canonical output when possible.
        // Version 5 appends physical implant type, never an open agreement, renter, due day or paid amount.
        // Version 6 appends supplier provenance; unmarked version-5 recordings remain shop implants.
        // Version 7 is a read-only cinema release: v4 fields plus the immutable film ID.
        internal static string Encode(Tape tape)
        {
            var c = tape.Content;
            // v3 has 13 separators, four single-character fields and five fixed-width GUIDs.
            int length = 5 * 32 + 13 + 4 + Digits((uint)tape.Complexity) + Digits((uint)c.Edits) +
                c.PrimaryTheme.Length + ListLength(c.ExtraContent) + ListLength(c.Faults);
            if (c.RecordedPrimaryBase.HasValue || c.IsRental)
                length += 2 + (c.RecordedPrimaryBase.HasValue ? Digits((uint)c.RecordedPrimaryBase.Value) : 0) +
                    Digits((uint)c.OriginalContrabandLevel);
            if (c.IsRental) length += 2;
            if (c.RentalThirdParty) length += 2;
            if (c.Release != null) length += 1 + c.Release.Id.Length;
            return string.Create(length, tape, Fill);
        }

        private static void Fill(Span<char> destination, Tape tape)
        {
            var c = tape.Content;
            var writer = new TapeWriter(destination);
            writer.Write(c.Release != null ? '7' : c.RentalThirdParty ? '6' :
                c.IsRental ? '5' : c.RecordedPrimaryBase.HasValue ? '4' : '3');
            writer.Separator();
            writer.Write(tape.Instance);
            writer.Separator();
            writer.Write(tape.Role == TapeRole.Raw ? 'r' : tape.Role == TapeRole.Finished ? 'f' : 'b');
            writer.Separator();
            writer.Write((uint)tape.Complexity);
            writer.Separator();
            writer.Write(tape.Recording);
            writer.Separator();
            writer.Write(tape.Source);
            writer.Separator();
            writer.Write(tape.LastJob);
            writer.Separator();
            writer.Write(tape.Revision);
            writer.Separator();
            writer.Write(c.PrimaryTheme);
            writer.Separator();
            writer.Write(c.ExtraContent);
            writer.Separator();
            writer.Write(c.Faults);
            writer.Separator();
            writer.Write((uint)c.Edits);
            writer.Separator();
            writer.Write(c.IsBlack ? '1' : '0');
            writer.Separator();
            writer.Write(c.HasSpecialTag ? '1' : '0');

            if (c.RecordedPrimaryBase.HasValue || c.IsRental)
            {
                writer.Separator();
                if (c.RecordedPrimaryBase.HasValue) writer.Write((uint)c.RecordedPrimaryBase.Value);
                writer.Separator();
                writer.Write((uint)c.OriginalContrabandLevel);
            }
            if (c.IsRental) { writer.Separator(); writer.Write((uint)c.Rental); }
            if (c.RentalThirdParty) { writer.Separator(); writer.Write('1'); }
            if (c.Release != null) { writer.Separator(); writer.Write(c.Release.Id); }
            if (!writer.Complete) throw new InvalidOperationException("Incorrect length for a tape payload.");
        }

        private static int ListLength(IReadOnlyList<string> names)
        {
            if (names.Count == 0) return 0;
            int length = names.Count - 1;
            for (int i = 0; i < names.Count; i++) length += names[i].Length;
            return length;
        }

        private static int Digits(uint n)
        {
            int count = 1;
            while (n >= 10) { n /= 10; count++; }
            return count;
        }

        private ref struct TapeWriter
        {
            private Span<char> remaining;
            internal TapeWriter(Span<char> remaining) => this.remaining = remaining;
            internal bool Complete => remaining.IsEmpty;
            internal void Separator() => Write('|');

            internal void Write(char ch)
            {
                remaining[0] = ch;
                remaining = remaining.Slice(1);
            }

            internal void Write(Guid value)
            {
                if (!value.TryFormat(remaining, out int count, "N"))
                    throw new InvalidOperationException("Not enough room for a tape identifier.");
                remaining = remaining.Slice(count);
            }

            internal void Write(uint value)
            {
                if (!value.TryFormat(remaining, out int count, provider: CultureInfo.InvariantCulture))
                    throw new InvalidOperationException("Not enough room for a tape number.");
                remaining = remaining.Slice(count);
            }

            internal void Write(string value)
            {
                value.AsSpan().CopyTo(remaining);
                remaining = remaining.Slice(value.Length);
            }

            internal void Write(IReadOnlyList<string> names)
            {
                for (int i = 0; i < names.Count; i++)
                {
                    if (i != 0) Write(',');
                    Write(names[i]);
                }
            }
        }

        internal static Tape? Read(string? text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return null;
            var data = text.AsSpan();
            Span<Range> fields = stackalloc Range[18];
            int count = Split(data, fields);
            if (count == 0 || data[fields[0]].Length != 1) return null;
            char version = data[0];
            bool legacy1 = count == 6 && version == '1';
            bool legacy2 = count == 7 && version == '2';
            bool withThirdParty = count == 18 && version == '6' && data[fields[17]].SequenceEqual("1".AsSpan());
            bool withRental = withThirdParty || (count == 17 && version == '5');
            bool withRelease = count == 17 && version == '7';
            bool withCatalog = withRelease || withRental || (count == 16 && version == '4');
            bool current = withCatalog || (count == 14 && version == '3');
            if (!legacy1 && !legacy2 && !current) return null;

            if (!Guid.TryParseExact(data[fields[1]], "N", out var id) || id == Guid.Empty ||
                !int.TryParse(data[fields[3]], NumberStyles.None, CultureInfo.InvariantCulture, out var complexity) ||
                !Guid.TryParseExact(data[fields[legacy1 ? 4 : 5]], "N", out var source) ||
                !Guid.TryParseExact(data[fields[legacy1 ? 5 : 6]], "N", out var last)) return null;
            Guid recording = source;
            if (!legacy1 && !Guid.TryParseExact(data[fields[4]], "N", out recording)) return null;
            Guid revision = recording;
            if (current && !Guid.TryParseExact(data[fields[7]], "N", out revision)) return null;

            var roleField = data[fields[2]];
            if (roleField.Length != 1) return null;
            char role = roleField[0];
            bool raw = role == (legacy1 ? 'm' : 'r');
            var content = raw && !current ? RecordingContent.OrdinarySupplierRaw : RecordingContent.Empty;
            if (current)
            {
                if (!uint.TryParse(data[fields[11]], NumberStyles.None, CultureInfo.InvariantCulture, out var editBits) ||
                    (!data[fields[12]].SequenceEqual("0".AsSpan()) && !data[fields[12]].SequenceEqual("1".AsSpan())) || (!data[fields[13]].SequenceEqual("0".AsSpan()) && !data[fields[13]].SequenceEqual("1".AsSpan()))) return null;
                int? primaryBase = null, contrabandLevel = null;
                RentalMode rental = RentalMode.None;
                if (withRental)
                {
                    if (role != 'f' || (!data[fields[16]].SequenceEqual("1".AsSpan()) && !data[fields[16]].SequenceEqual("2".AsSpan()))) return null;
                    rental = data[fields[16]].SequenceEqual("1".AsSpan()) ? RentalMode.Standard : RentalMode.Tracked;
                }
                if (withCatalog)
                {
                    if (!withRental || data[fields[14]].Length != 0)
                    {
                        if (!int.TryParse(data[fields[14]], NumberStyles.None, CultureInfo.InvariantCulture, out var price)) return null;
                        primaryBase = price;
                    }
                    if (!int.TryParse(data[fields[15]], NumberStyles.None, CultureInfo.InvariantCulture, out var level)) return null;
                    contrabandLevel = level;
                }
                var loaded = RecordingContent.ReadFields(data[fields[8]], data[fields[9]], data[fields[10]], (EditKind)editBits, data[fields[12]].SequenceEqual("1".AsSpan()),
                    data[fields[13]].SequenceEqual("1".AsSpan()), primaryBase, contrabandLevel, rental, withThirdParty);
                if (withRelease)
                {
                    if (role != 'f' || !(CinemaRelease.ForSavedId(data[fields[16]].ToString()) is CinemaRelease film)) return null;
                    if (film == CinemaRelease.Gold && (source != Guid.Empty || last != Guid.Empty ||
                        revision != recording || primaryBase != CinemaRelease.GoldPrice ||
                        data[fields[9]].Length != 0 || data[fields[10]].Length != 0)) return null;
                    loaded = loaded?.WithRelease(film);
                }
                if (loaded == null) return null;
                content = loaded;
            }

            bool noOrigin = source == Guid.Empty && last == Guid.Empty;
            bool noRecording = recording == Guid.Empty && revision == Guid.Empty;
            if (raw && Tape.ValidComplexity(complexity) && noRecording && noOrigin && content.Edits == EditKind.None)
                return Tape.Raw(id, complexity, content);
            if (role == 'b' && complexity == 0 && noRecording && noOrigin && !content.IsBlack &&
                !content.HasSpecialTag && content.PrimaryTheme.Length == 0 && content.ExtraContent.Count == 0 &&
                content.Faults.Count == 0 && content.Edits == EditKind.None)
                return Tape.Blank(id);

            bool finished = role == (legacy1 ? 'c' : 'f');
            bool copyOrigin = source != Guid.Empty && source != id && last != Guid.Empty;
            if (finished && Tape.ValidComplexity(complexity) && recording != Guid.Empty && revision != Guid.Empty &&
                (copyOrigin || (!legacy1 && noOrigin)))
                return Tape.RestoreFinished(id, complexity, recording, revision, source, last, content);
            return null;
        }

        private static int Split(ReadOnlySpan<char> text, Span<Range> fields)
        {
            int count = 0, start = 0;
            int length;
            while ((length = text.Slice(start).IndexOf('|')) >= 0)
            {
                if (count == fields.Length - 1) return 0;
                int separator = start + length;
                fields[count++] = new Range(start, separator);
                start = separator + 1;
            }
            fields[count++] = new Range(start, text.Length);
            return count;
        }
    }
}
