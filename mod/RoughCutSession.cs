using System;

namespace BraindanceExpansion
{
    // A session never owns any inventory or charge. Reopening the same master gives
    // the same three signals without consuming any of the game's random sequence.
    internal sealed class RoughCutSession
    {
        internal const int Width = 440, Height = 280, WaveX = 76, Samples = 300;
        internal const int SpeedX = 224, SpeedY = 7, SpeedWidth = 52, SpeedHeight = 24;
        internal const int FirstRow = 38, RowStep = 55, RowHeight = 51;
        internal const int DialX = 44, DialY = 237, MeterX = 106, MeterWidth = 156;
        internal const int Steps = 24;
        internal static int GradeFor(int complexity) => complexity < 6 ? 0 : complexity < 12 ? 1 : complexity < 20 ? 2 : 3;
        internal enum Hit { None, Close, Speed, Select, Cut, Minus, Plus, Dial, Meter, Finish }
        internal readonly Track[] Tracks;
        internal int Selected { get; private set; }
        internal int Speed { get; private set; } = 1;
        internal Track Current => Tracks[Selected];
        internal bool Ready => Tracks[0].Ready && Tracks[1].Ready && Tracks[2].Ready;

        internal sealed class Track
        {
            private readonly byte[] signal = new byte[Samples];
            private readonly int[] starts, lengths;
            internal int GapCount => starts.Length;
            internal readonly int Tolerance;
            private int removed, mask;
            internal readonly int Target;
            internal int Level { get; private set; }
            internal int Cuts { get; private set; }
            internal bool Trimmed => Cuts == GapCount;
            internal bool InRange(int step) => Math.Abs(step - Target) <= Tolerance;
            internal bool Ready => Trimmed && InRange(Level);

            internal readonly int ColumnsPerSecond;
            private int offset;

            internal Track(Random rng, int channel, int grade, int columnsPerSecond)
            {
                ColumnsPerSecond = columnsPerSecond;
                int count = Math.Max(2, grade + 1);
                Tolerance = grade == 0 ? 2 : grade == 3 ? 0 : 1;
                starts = new int[count];
                lengths = new int[count];
                // One gap per interval. Keep shoulders on both sides for clear splice boundaries.
                int span = Samples / count;
                for (int i = 0; i < count; i++)
                {
                    int width = 30 - grade * 4 + rng.Next(9);
                    lengths[i] = width;
                    starts[i] = i * span + rng.Next(16, span - width - 15);
                }
                Target = rng.Next(6, 19);
                Level = Target <= 12 ? rng.Next(18, 24) : rng.Next(1, 7);
                // Different source envelopes: sharp audio transients, frame blocks and thermal rises.
                double phase = rng.NextDouble() * 6.28;
                for (int x = 0; x < Samples; x++)
                {
                    double v;
                    if (channel == 0)
                        v = (0.27 + 0.73 * Math.Abs(Math.Sin(x * .073 + phase))) *
                            (.25 + .75 * rng.NextDouble());
                    else if (channel == 1)
                    {
                        int frame = x / 7;
                        v = .16 + .69 * Math.Abs(Math.Sin(frame * .44 + phase)) + (x % 7 < 2 ? .15 : 0);
                    }
                    else
                        v = .15 + .57 * (.5 + .5 * Math.Sin(x * .066 + phase)) +
                            .24 * Math.Abs(Math.Sin(x * .139 + phase));
                    signal[x] = (byte)Math.Max(2, Math.Min(18, (int)(v * 18 + .5)));
                }
            }

            internal bool AdvanceWave(double seconds)
            {
                int next = (int)(seconds * ColumnsPerSecond) % Samples;
                if (next == offset) return false;
                offset = next;
                return true;
            }

            internal int WaveColumn(int x) =>
                (uint)x < Samples ? (x + offset) % Samples : -1;

            // Map screen columns to surviving samples. A splice closes the actual
            // gap, preserves the signal on either side and refits the entire trace.
            private int Source(int column)
            {
                int x = column * (Samples - removed) / Samples;
                for (int i = 0; i < GapCount; i++)
                    if ((mask & (1 << i)) != 0 && x >= starts[i]) x += lengths[i];
                return x;
            }

            internal int Gap(int column)
            {
                if (column < 0 || column >= Samples || Trimmed) return -1;
                int x = Source(column);
                for (int i = 0; i < GapCount; i++)
                    if ((mask & (1 << i)) == 0 && x >= starts[i] && x < starts[i] + lengths[i]) return i;
                return -1;
            }

            internal int Amplitude(int column)
            {
                if (Gap(column) >= 0) return 0;
                int peak = signal[Source(column)];
                return Math.Min(20, Math.Max(1, (peak * (36 + Level - Target) + 18) / 36));
            }

            internal bool Cut(int column)
            {
                int gap = Gap(column);
                if (gap < 0) return false;
                mask |= 1 << gap;
                removed += lengths[gap];
                Cuts++;
                return true;
            }

            internal bool Tune(int value)
            {
                if (!Trimmed) return false;
                value = Math.Max(0, Math.Min(Steps, value));
                if (Level == value) return false;
                Level = value;
                return true;
            }
        }

        internal RoughCutSession(Guid master, int grade)
        {
            if ((uint)grade > 3) throw new ArgumentOutOfRangeException(nameof(grade));
            var rng = new Random(master.GetHashCode());
            // Draw speeds without replacement, independently of the master's signal seed.
            var tempo = new Random(Guid.NewGuid().GetHashCode());
            int[] speeds = { 24, 30, 36 };
            Tracks = new Track[3];
            for (int i = 0; i < Tracks.Length; i++)
            {
                int pick = tempo.Next(i, speeds.Length);
                Tracks[i] = new Track(rng, i, grade, speeds[pick]);
                speeds[pick] = speeds[i];
            }
        }

        internal static int Row(int y) => (y - FirstRow) / RowStep;

        // Only scale new time, keeping each track's fractional position across speed changes.
        private double lastElapsed, waveTime;
        internal bool AdvanceWave(double elapsedSeconds)
        {
            waveTime += (elapsedSeconds - lastElapsed) * Speed;
            lastElapsed = elapsedSeconds;
            bool changed = false;
            foreach (var track in Tracks) changed |= track.AdvanceWave(waveTime);
            return changed;
        }

        internal Hit At(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height) return Hit.None;
            if (x >= SpeedX && x < SpeedX + SpeedWidth && y >= SpeedY && y < SpeedY + SpeedHeight) return Hit.Speed;
            if (x >= 398 && x < 430 && y >= 5 && y < 34) return Hit.Close;
            if (y >= FirstRow && y < FirstRow + 3 * RowStep && x >= 14 && x < 426 &&
                (y - FirstRow) % RowStep < RowHeight)
            {
                if (Row(y) != Selected) return Hit.Select;
                if (Current.Gap(Current.WaveColumn(x - WaveX)) >= 0) return Hit.Cut;
            }
            if (y < 211 || y > 263) return Hit.None;
            if (Ready && x >= 309 && x < 425 && y >= 216 && y <= 257) return Hit.Finish;
            if (!Current.Trimmed) return Hit.None;
            if (x >= 19 && x < 69) return Hit.Dial;
            if (y < 219 || y > 255) return Hit.None;
            if (x >= 73 && x < 101) return Hit.Minus;
            if (x >= 268 && x < 296) return Hit.Plus;
            if (x >= MeterX - 3 && x <= MeterX + MeterWidth + 3) return Hit.Meter;
            return Hit.None;
        }

        internal bool Click(int x, int y)
        {
            switch (At(x, y))
            {
                case Hit.Speed: Speed = Speed == 1 ? 2 : 1; return true;
                case Hit.Select: Selected = Row(y); return true;
                case Hit.Cut: return Current.Cut(Current.WaveColumn(x - WaveX));
                case Hit.Minus: return Current.Tune(Current.Level - 1);
                case Hit.Plus: return Current.Tune(Current.Level + 1);
                case Hit.Meter: return Slide(x);
                case Hit.Dial: return Turn(x, y);
                default: return false;
            }
        }

        internal bool Slide(int x) =>
            Current.Tune(((x - MeterX) * Steps + MeterWidth / 2) / MeterWidth);
        internal bool Turn(int x, int y)
        {
            int dx = x - DialX, dy = y - DialY;
            if (dx * dx + dy * dy < 16) return false;
            double angle = Math.Atan2(dx, -dy);
            if (Math.Abs(angle) > 2.65) return false;
            return Current.Tune((int)Math.Round(Steps * (.5 + angle / (1.5 * Math.PI))));
        }
    }
}
