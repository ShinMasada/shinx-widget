using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace ShinxWidget
{
    internal sealed class Berry
    {
        internal readonly string Id, Name;
        internal Berry(string id, string name) { Id = id; Name = name; }
    }

    internal enum EncounterRarity { Common = 68, Uncommon = 22, Rare = 6, Legendary = 1, Mythical = 2 }

    internal sealed class Visitor
    {
        internal readonly string Id, Name, Favorite, Greeting;
        internal readonly int Clearing;
        internal readonly EncounterRarity Rarity;
        internal readonly bool IsShiny, OnWater;
        internal readonly Visitor ShinyForm;
        internal string Key { get { return IsShiny ? Id + "/shiny" : Id; } }
        internal string DisplayName { get { return IsShiny ? "Shiny " + Name : Name; } }
        internal string DexNumber { get { return "#" + Id.TrimStart('0').PadLeft(3, '0'); } }

        internal Visitor(string id, string name, int clearing, string favorite, string greeting,
            EncounterRarity rarity = EncounterRarity.Common, bool shiny = false, bool onWater = false)
        {
            Id = id;
            Name = name;
            Clearing = clearing;
            Favorite = favorite;
            Greeting = greeting;
            Rarity = rarity;
            IsShiny = shiny;
            OnWater = onWater;
            if (!shiny && clearing >= 0) ShinyForm = new Visitor(id, name, clearing, favorite, greeting, rarity, true, onWater);
        }
    }

    internal static class WorldCatalog
    {
        internal static readonly Berry[] Berries = {
            new Berry("oran", "Oran"), new Berry("pecha", "Pecha"), new Berry("cheri", "Cheri"),
            new Berry("chesto", "Chesto"), new Berry("rawst", "Rawst"), new Berry("aspear", "Aspear"),
            new Berry("lum", "Lum"), new Berry("sitrus", "Sitrus")
        };
        internal const int IslandClearing = 3;
        internal static readonly string[] Clearings = { "Cloverbank", "Dewfall Grove", "Lantern Hollow", "Tideglass Island" };
        internal static readonly Visitor Lead = new Visitor("0403", "Shinx", -1, "oran", "Shinx trots over to greet you.");
        internal static readonly Visitor[] Visitors = {
            new Visitor("0001", "Bulbasaur", 0, "rawst", "Bulbasaur stretches in a patch of sunlight."),
            new Visitor("0010", "Caterpie", 0, "pecha", "Caterpie waves its little antennae."),
            new Visitor("0025", "Pikachu", 0, "cheri", "Pikachu gives you a tiny wave."),
            new Visitor("0060", "Poliwag", 0, "chesto", "Poliwag pats its feet against the bank."),
            new Visitor("0183", "Marill", 0, "oran", "Marill splashes at the water’s edge."),
            new Visitor("0393", "Piplup", 0, "aspear", "Piplup straightens up to say hello."),
            new Visitor("0133", "Eevee", 1, "pecha", "Eevee tilts its head and twitches an ear."),
            new Visitor("0037", "Vulpix", 1, "cheri", "Vulpix shakes the dew from its tails."),
            new Visitor("0043", "Oddish", 1, "rawst", "Oddish sways its leaves like a little fan."),
            new Visitor("0216", "Teddiursa", 1, "sitrus", "Teddiursa sniffs the berry-scented air."),
            new Visitor("0387", "Turtwig", 1, "lum", "Turtwig looks up from a fallen leaf."),
            new Visitor("0152", "Chikorita", 1, "aspear", "Chikorita waves the leaf on its head."),
            new Visitor("0004", "Charmander", 2, "cheri", "Charmander holds its tail up like a lantern."),
            new Visitor("0155", "Cyndaquil", 2, "oran", "Cyndaquil peeks out from its warm spot."),
            new Visitor("0255", "Torchic", 2, "sitrus", "Torchic gives a bright little chirp."),
            new Visitor("0447", "Riolu", 2, "chesto", "Riolu pauses its footwork to greet you."),
            new Visitor("0427", "Buneary", 2, "lum", "Buneary makes a springy little hop."),
            new Visitor("0300", "Skitty", 2, "pecha", "Skitty chases its tail, then looks up at you."),
            new Visitor("0003", "Venusaur", 0, "rawst", "Venusaur settles into the sunlight.", EncounterRarity.Rare),
            new Visitor("0026", "Raichu", 0, "cheri", "Raichu gives its tail a little flick.", EncounterRarity.Uncommon),
            new Visitor("0054", "Psyduck", 0, "chesto", "Psyduck blinks at its reflection."),
            new Visitor("0079", "Slowpoke", 0, "pecha", "Slowpoke lifts one paw in a very slow wave."),
            new Visitor("0174", "Igglybuff", 0, "pecha", "Igglybuff hums a few notes."),
            new Visitor("0184", "Azumarill", 0, "oran", "Azumarill listens to the water.", EncounterRarity.Uncommon),
            new Visitor("0194", "Wooper", 0, "aspear", "Wooper greets you with a big smile."),
            new Visitor("0270", "Lotad", 0, "rawst", "Lotad shakes a drop off its leaf."),
            new Visitor("0350", "Milotic", 0, "sitrus", "Milotic glides out of the shallows.", EncounterRarity.Rare),
            new Visitor("0245", "Suicune", 0, "lum", "Suicune pauses at the water’s edge.", EncounterRarity.Legendary),
            new Visitor("0492", "Shaymin", 0, "sitrus", "Shaymin peeks through the clover.", EncounterRarity.Mythical),
            new Visitor("0285", "Shroomish", 1, "chesto", "Shroomish peeks out of the shade."),
            new Visitor("0287", "Slakoth", 1, "oran", "Slakoth gives you a sleepy smile."),
            new Visitor("0434", "Stunky", 1, "pecha", "Stunky twists around to look at you."),
            new Visitor("0417", "Pachirisu", 1, "cheri", "Pachirisu fluffs up its tail."),
            new Visitor("0470", "Leafeon", 1, "rawst", "Leafeon stretches in a patch of sun.", EncounterRarity.Uncommon),
            new Visitor("0045", "Vileplume", 1, "rawst", "Vileplume sways beneath the trees.", EncounterRarity.Uncommon),
            new Visitor("0217", "Ursaring", 1, "sitrus", "Ursaring sniffs for ripe berries.", EncounterRarity.Rare),
            new Visitor("0390", "Chimchar", 1, "aspear", "Chimchar pats the ground beside it."),
            new Visitor("0468", "Togekiss", 1, "pecha", "Togekiss floats gently to the ground.", EncounterRarity.Rare),
            new Visitor("0251", "Celebi", 1, "lum", "Celebi drifts between the ferns.", EncounterRarity.Mythical),
            new Visitor("0151", "Mew", 1, "sitrus", "Mew twirls lazily in the air.", EncounterRarity.Mythical),
            new Visitor("0038", "Ninetales", 2, "lum", "Ninetales fans out its tails by the fire.", EncounterRarity.Rare),
            new Visitor("0058", "Growlithe", 2, "cheri", "Growlithe wags its tail at you."),
            new Visitor("0077", "Ponyta", 2, "aspear", "Ponyta taps one hoof on the path."),
            new Visitor("0156", "Quilava", 2, "oran", "Quilava settles into a warm spot.", EncounterRarity.Uncommon),
            new Visitor("0256", "Combusken", 2, "sitrus", "Combusken practices its footwork.", EncounterRarity.Uncommon),
            new Visitor("0322", "Numel", 2, "chesto", "Numel blinks slowly in the warm air."),
            new Visitor("0405", "Luxray", 2, "cheri", "Luxray watches from the edge of camp.", EncounterRarity.Rare),
            new Visitor("0448", "Lucario", 2, "aspear", "Lucario greets you with a quiet nod.", EncounterRarity.Rare),
            new Visitor("0385", "Jirachi", 2, "sitrus", "Jirachi drifts toward the firelight.", EncounterRarity.Mythical),
            new Visitor("0243", "Raikou", 2, "lum", "Raikou pads quietly into the hollow.", EncounterRarity.Legendary),
            new Visitor("0250", "Ho-Oh", 2, "cheri", "Ho-Oh folds its wings as it lands.", EncounterRarity.Legendary),
            new Visitor("0007", "Squirtle", 0, "oran", "Squirtle kicks up a little splash."),
            new Visitor("0039", "Jigglypuff", 0, "pecha", "Jigglypuff hums by the path."),
            new Visitor("0016", "Pidgey", 0, "chesto", "Pidgey preens in the grass."),
            new Visitor("0187", "Hoppip", 0, "aspear", "Hoppip bobs on a warm breeze."),
            new Visitor("0399", "Bidoof", 0, "rawst", "Bidoof looks up from a twig."),
            new Visitor("0009", "Blastoise", 0, "sitrus", "Blastoise takes a break beside the bank.", EncounterRarity.Rare),
            new Visitor("0012", "Butterfree", 1, "pecha", "Butterfree hovers over the flowers."),
            new Visitor("0046", "Paras", 1, "chesto", "Paras scuttles through the moss."),
            new Visitor("0048", "Venonat", 1, "lum", "Venonat peeks out beneath a fern."),
            new Visitor("0167", "Spinarak", 1, "cheri", "Spinarak drops from a leafy branch."),
            new Visitor("0273", "Seedot", 1, "oran", "Seedot rocks gently in the shade."),
            new Visitor("0286", "Breloom", 1, "rawst", "Breloom stretches beside a fallen log.", EncounterRarity.Uncommon),
            new Visitor("0027", "Sandshrew", 2, "oran", "Sandshrew brushes dust off its claws."),
            new Visitor("0041", "Zubat", 2, "chesto", "Zubat flutters past the firelight."),
            new Visitor("0104", "Cubone", 2, "sitrus", "Cubone sits on a warm rock."),
            new Visitor("0228", "Houndour", 2, "cheri", "Houndour sniffs the breeze."),
            new Visitor("0303", "Mawile", 2, "pecha", "Mawile steps out from the rocks.", EncounterRarity.Uncommon),
            new Visitor("0244", "Entei", 2, "lum", "Entei rests in the warmth of the hollow.", EncounterRarity.Legendary),
            new Visitor("0129", "Magikarp", IslandClearing, "oran", "Magikarp splashes in the shallows.", onWater: true),
            new Visitor("0130", "Gyarados", IslandClearing, "sitrus", "Gyarados circles the reef.", EncounterRarity.Rare, onWater: true),
            new Visitor("0116", "Horsea", IslandClearing, "pecha", "Horsea blows a bubble.", onWater: true),
            new Visitor("0117", "Seadra", IslandClearing, "aspear", "Seadra peeks out from the reef.", EncounterRarity.Uncommon, onWater: true),
            new Visitor("0230", "Kingdra", IslandClearing, "lum", "Kingdra glides along the reef.", EncounterRarity.Rare, onWater: true),
            new Visitor("0120", "Staryu", IslandClearing, "sitrus", "Staryu twinkles beside a tide pool."),
            new Visitor("0098", "Krabby", IslandClearing, "cheri", "Krabby scuttles along the wet sand."),
            new Visitor("0099", "Kingler", IslandClearing, "oran", "Kingler taps a shell with its claw.", EncounterRarity.Uncommon),
            new Visitor("0131", "Lapras", IslandClearing, "aspear", "Lapras sings softly out in the lagoon.", EncounterRarity.Rare, onWater: true),
            new Visitor("0090", "Shellder", IslandClearing, "chesto", "Shellder peeks out from its shell.", onWater: true),
            new Visitor("0072", "Tentacool", IslandClearing, "rawst", "Tentacool drifts through the shallows.", onWater: true),
            new Visitor("0222", "Corsola", IslandClearing, "pecha", "Corsola wobbles on a rocky ledge.", onWater: true),
            new Visitor("0278", "Wingull", IslandClearing, "oran", "Wingull floats above the beach."),
            new Visitor("0279", "Pelipper", IslandClearing, "rawst", "Pelipper lands with its bill tucked in.", EncounterRarity.Uncommon),
            new Visitor("0320", "Wailmer", IslandClearing, "sitrus", "Wailmer blows a spritz of seawater.", EncounterRarity.Uncommon, onWater: true),
            new Visitor("0363", "Spheal", IslandClearing, "aspear", "Spheal rolls down a patch of wet sand."),
            new Visitor("0418", "Buizel", IslandClearing, "cheri", "Buizel spins its tail in the breeze."),
            new Visitor("0382", "Kyogre", IslandClearing, "lum", "Kyogre glides quietly past the reef.", EncounterRarity.Legendary, onWater: true),
        };

        private static readonly Dictionary<string, Visitor> Forms = Visitors.SelectMany(visitor => new[] { visitor, visitor.ShinyForm })
            .ToDictionary(visitor => visitor.Key);

        internal static Visitor Find(string key)
        {
            Visitor visitor;
            return key != null && Forms.TryGetValue(key, out visitor) ? visitor : null;
        }

        internal static List<Visitor> Encounter(int clearing, int capacity, Random random, Predicate<Visitor> isFriend,
            Visitor invited, int shinyDenominator, IReadOnlyList<Visitor> away)
        {
            var arrived = new List<Visitor>();
            var awaySpecies = new HashSet<string>(away.Select(visitor => visitor.Id));
            var locals = Visitors.Where(entry => entry.Clearing == clearing && !awaySpecies.Contains(entry.Id)).ToList();
            if (invited != null && !away.Contains(invited) && invited.Clearing == clearing && capacity > 0)
            {
                arrived.Add(invited);
                locals.RemoveAll(entry => entry.Id == invited.Id);
            }
            var friends = locals.Where(entry => isFriend(entry)).ToList();
            while (friends.Count > 0 && arrived.Count < Math.Min(2, capacity))
            {
                var friend = Draw(friends, random, false);
                arrived.Add(RollForm(friend, random, shinyDenominator));
                locals.Remove(friend);
            }
            var wild = locals.Where(entry => !isFriend(entry)).ToList();
            while (arrived.Count < capacity && locals.Count > 0)
            {
                var visitor = wild.Count > 0 ? Draw(wild, random, true) : Draw(locals, random, true);
                locals.Remove(visitor);
                arrived.Add(RollForm(visitor, random, shinyDenominator));
            }
            for (int i = arrived.Count - 1; i > 0; i--)
            {
                int slot = random.Next(i + 1);
                var visitor = arrived[i];
                arrived[i] = arrived[slot];
                arrived[slot] = visitor;
            }
            return arrived;
        }

        private static Visitor RollForm(Visitor visitor, Random random, int shinyDenominator)
        {
            return shinyDenominator > 0 && random.Next(shinyDenominator) == 0 ? visitor.ShinyForm : visitor;
        }

        private static Visitor Draw(List<Visitor> pool, Random random, bool weighted)
        {
            int index = 0;
            if (weighted)
            {
                int ticket = random.Next(pool.Sum(entry => (int)entry.Rarity));
                while ((ticket -= (int)pool[index].Rarity) >= 0) index++;
            }
            else index = random.Next(pool.Count);
            var visitor = pool[index];
            pool.RemoveAt(index);
            return visitor;
        }

        internal static string BerryName(string id)
        {
            return Berries.First(berry => berry.Id == id).Name;
        }
    }

    internal sealed class DesktopInvitation
    {
        public string Key { get; set; }
        public bool Guest { get; set; }
    }

    internal sealed class WorldSave
    {
        public Dictionary<string, int> Pouch { get; set; }
        public Dictionary<string, int> Friendship { get; set; }
        public Dictionary<string, long> ForageReadyAt { get; set; }
        public bool ShowPokemonNames { get; set; }
        public List<DesktopInvitation> DesktopInvitations { get; set; }
        // Read the original single-companion fields when opening an older save.
        public string DesktopFriend { get; set; }
        public bool DesktopGuest { get; set; }

        public WorldSave()
        {
            Pouch = WorldCatalog.Berries.ToDictionary(berry => berry.Id, berry => berry.Id == "oran" ? 6 : 3);
            Friendship = new Dictionary<string, int>();
            ForageReadyAt = new Dictionary<string, long>();
            DesktopInvitations = new List<DesktopInvitation>();
            ShowPokemonNames = true;
        }

        internal WorldSave Copy()
        {
            return new WorldSave
            {
                Pouch = new Dictionary<string, int>(Pouch),
                Friendship = new Dictionary<string, int>(Friendship),
                ForageReadyAt = new Dictionary<string, long>(ForageReadyAt),
                ShowPokemonNames = ShowPokemonNames,
                DesktopInvitations = new List<DesktopInvitation>(DesktopInvitations)
            };
        }
    }

    internal sealed class WorldState
    {
        internal const int FriendAt = 4;
        internal const int ForageSeconds = 22;
        private readonly string path;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private WorldSave data;
        private IReadOnlyList<Visitor> desktopFriends;
        internal event Action Changed;

        internal WorldState() : this(Path.Combine(FocusSettings.Folder, "world.json")) { }

        internal WorldState(string path)
        {
            this.path = path;
            try
            {
                if (File.Exists(path)) data = json.Deserialize<WorldSave>(File.ReadAllText(path));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            if (data == null) data = new WorldSave();
            if (data.Pouch == null) data.Pouch = new Dictionary<string, int>();
            if (data.Friendship == null) data.Friendship = new Dictionary<string, int>();
            if (data.ForageReadyAt == null) data.ForageReadyAt = new Dictionary<string, long>();
            if (data.DesktopInvitations == null) data.DesktopInvitations = new List<DesktopInvitation>();
            if (data.DesktopInvitations.Count == 0 && data.DesktopFriend != null)
                data.DesktopInvitations.Add(new DesktopInvitation { Key = data.DesktopFriend, Guest = data.DesktopGuest });
            var seen = new HashSet<string>();
            data.DesktopInvitations = data.DesktopInvitations.Where(invite =>
            {
                if (invite == null) return false;
                var visitor = WorldCatalog.Find(invite.Key);
                return visitor != null && (invite.Guest || Bond(visitor) == FriendAt) && seen.Add(invite.Key);
            }).ToList();
            UpdateDesktopFriends();
        }

        internal int Count(string berry)
        {
            int count;
            return berry != null && data.Pouch.TryGetValue(berry, out count) ? Math.Max(0, Math.Min(99, count)) : 0;
        }

        internal int Bond(Visitor visitor)
        {
            int points;
            return data.Friendship.TryGetValue(visitor.Key, out points) ? Math.Max(0, Math.Min(FriendAt, points)) : 0;
        }

        internal int FriendCount
        {
            get { return WorldCatalog.Visitors.Count(visitor => Bond(visitor) == FriendAt || Bond(visitor.ShinyForm) == FriendAt); }
        }

        internal IReadOnlyList<Visitor> DesktopFriends { get { return desktopFriends; } }

        internal bool InviteDesktopFriend(Visitor visitor, bool inviteGuest = false)
        {
            if (visitor == null || visitor != WorldCatalog.Find(visitor.Key)) return false;
            bool guest = Bond(visitor) != FriendAt;
            if (guest && !inviteGuest) return false;
            if (desktopFriends.Contains(visitor)) return true;
            var updated = data.Copy();
            updated.DesktopInvitations.Add(new DesktopInvitation { Key = visitor.Key, Guest = guest });
            Commit(updated);
            return true;
        }

        internal bool ReturnDesktopFriend(Visitor visitor)
        {
            if (!desktopFriends.Contains(visitor)) return false;
            var updated = data.Copy();
            updated.DesktopInvitations.RemoveAll(invite => invite.Key == visitor.Key);
            Commit(updated);
            return true;
        }

        internal void ReturnAllDesktopFriends()
        {
            if (desktopFriends.Count == 0) return;
            var updated = data.Copy();
            updated.DesktopInvitations.Clear();
            Commit(updated);
        }

        private void UpdateDesktopFriends()
        {
            desktopFriends = Array.AsReadOnly(data.DesktopInvitations.Select(invite => WorldCatalog.Find(invite.Key)).ToArray());
        }

        internal bool ShowPokemonNames { get { return data.ShowPokemonNames; } }

        internal void SetShowPokemonNames(bool visible)
        {
            if (data.ShowPokemonNames == visible) return;
            var updated = data.Copy();
            updated.ShowPokemonNames = visible;
            Commit(updated);
        }

        internal bool Take(string berry)
        {
            if (Count(berry) == 0) return false;
            var updated = data.Copy();
            updated.Pouch[berry] = Count(berry) - 1;
            Commit(updated);
            return true;
        }

        internal void Restore(string berry)
        {
            var updated = data.Copy();
            updated.Pouch[berry] = Math.Min(99, Count(berry) + 1);
            Commit(updated);
        }

        internal bool Gift(Visitor visitor, string berry)
        {
            if (Count(berry) == 0 || visitor == WorldCatalog.Lead) return false;
            var updated = data.Copy();
            updated.Pouch[berry] = Count(berry) - 1;
            int previous = Bond(visitor);
            updated.Friendship[visitor.Key] = Math.Min(FriendAt, previous + (visitor.Favorite == berry ? 2 : 1));
            Commit(updated);
            return previous < FriendAt && Bond(visitor) == FriendAt;
        }

        internal string BerryAt(int clearing, int bush)
        {
            return WorldCatalog.Berries[(clearing * 3 + bush) % WorldCatalog.Berries.Length].Id;
        }

        internal int WaitForBush(int clearing, int bush, long now)
        {
            long ready;
            return data.ForageReadyAt.TryGetValue(clearing + "/" + bush, out ready)
                ? (int)Math.Max(0, Math.Min(ForageSeconds, ready - now)) : 0;
        }

        internal int Forage(int clearing, int bush, long now)
        {
            if (WaitForBush(clearing, bush, now) != 0) return 0;
            string berry = BerryAt(clearing, bush);
            int amount = Math.Min(3, 99 - Count(berry));
            if (amount == 0) return 0;
            var updated = data.Copy();
            updated.Pouch[berry] = Count(berry) + amount;
            updated.ForageReadyAt[clearing + "/" + bush] = now + ForageSeconds;
            Commit(updated);
            return amount;
        }

        private void Commit(WorldSave updated)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, json.Serialize(updated));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            data = updated;
            UpdateDesktopFriends();
            if (Changed != null) Changed();
        }
    }
}
