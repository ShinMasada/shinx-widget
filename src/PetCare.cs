using System;
using System.IO;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal enum CareAction { Feed, Play, Nap, Wake }

    internal sealed class PetCare
    {
        private const int NapSeconds = 18;
        private static readonly string FilePath = Path.Combine(FocusSettings.Folder, "pet.json");

        public double Fullness { get; set; }
        public double Mood { get; set; }
        public double Energy { get; set; }
        public long UpdatedAt { get; set; }
        public long NapUntil { get; set; }
        public bool KeepStatsFull { get; set; }

        public PetCare()
        {
            RefillStats();
            UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        internal static PetCare Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var saved = new JavaScriptSerializer().Deserialize<PetCare>(File.ReadAllText(FilePath));
                    if (saved != null)
                    {
                        if (saved.KeepStatsFull) saved.RefillStats();
                        return saved;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new PetCare();
        }

        private static double Bound(double value)
        {
            return Math.Max(0, Math.Min(100, value));
        }

        internal bool IsNapping { get { return NapUntil > UpdatedAt; } }

        internal string Summary
        {
            get { return String.Format("Fullness {0:0}  •  Mood {1:0}  •  Energy {2:0}", Fullness, Mood, Energy); }
        }

        internal void Advance(long now)
        {
            if (now <= UpdatedAt) return;
            if (!KeepStatsFull)
            {
                double hours = Math.Min(72 * 3600, now - (double)UpdatedAt) / 3600;
                double napping = Math.Max(0, Math.Min(now, NapUntil) - (double)UpdatedAt);
                Fullness = Bound(Fullness - 5 * hours);
                Mood = Bound(Mood - 3 * hours);
                Energy = Bound(Energy - 2 * hours + Math.Min(NapSeconds, napping) * (30.0 / NapSeconds));
            }
            UpdatedAt = now;
            if (NapUntil <= now) NapUntil = 0;
        }

        private void RefillStats()
        {
            Fullness = Mood = Energy = 100;
        }

        internal PetCare WithStatSettings(long now, bool keepFull, bool refill)
        {
            var updated = (PetCare)MemberwiseClone();
            updated.Advance(now);
            updated.KeepStatsFull = keepFull;
            if (keepFull || refill) updated.RefillStats();
            return updated;
        }

        internal string Apply(CareAction action, long now)
        {
            Advance(now);
            switch (action)
            {
                case CareAction.Feed:
                    NapUntil = 0;
                    Fullness = Bound(Fullness + 27);
                    return "Shinx had a snack";
                case CareAction.Play:
                    if (Energy < 15) return "Shinx is too tired to play";
                    NapUntil = 0;
                    Mood = Bound(Mood + 22);
                    if (!KeepStatsFull) Energy = Bound(Energy - 15);
                    return "Shinx played with you";
                case CareAction.Nap:
                    if (IsNapping) return "Shinx is already napping";
                    NapUntil = UpdatedAt + NapSeconds;
                    return "Shinx is taking a nap";
                case CareAction.Wake:
                    NapUntil = 0;
                    return "Shinx woke up";
                default: throw new ArgumentOutOfRangeException("action");
            }
        }

        internal void Save()
        {
            Directory.CreateDirectory(FocusSettings.Folder);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
            else File.Move(temporary, FilePath);
        }
    }
}
