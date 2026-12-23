using System;
using System.IO;
using DressmakerVersus.Net;
using Newtonsoft.Json;
using Steamworks;

namespace DressmakerVersus
{
    /// <summary>
    /// Remembers the match we're in, on disk, so that if the game closes unexpectedly (a crash, or Windows
    /// pulling it down) the next start goes straight back to it. Cleared whenever we leave on purpose
    /// or the match ends, so a normal start never tries to rejoin anything.
    /// </summary>
    internal static class Rejoin
    {
        /// <summary>A match this old is surely over.</summary>
        private static readonly TimeSpan MaxAge = TimeSpan.FromHours(3);

        private class Ticket
        {
            public ulong lobby;
            public int savings;
            public DateTime savedUtc;
        }

        private static string FilePath => Path.Combine(Plugin.DataDir, "rejoin.json");

        /// <summary>The lobby we're trying to get back into after a restart, or Nil.</summary>
        public static CSteamID Attempting { get; private set; } = CSteamID.Nil;

        public static void Save()
        {
            if (!SteamLobby.InLobby) return;
            try
            {
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(new Ticket
                {
                    lobby = SteamLobby.Lobby.m_SteamID,
                    savings = Round.Savings,
                    savedUtc = DateTime.UtcNow,
                }));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't note the match for rejoining: " + e.Message); }
        }

        public static void Clear()
        {
            Attempting = CSteamID.Nil;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't clear the rejoin note: " + e.Message); }
        }

        private static Ticket Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var t = JsonConvert.DeserializeObject<Ticket>(File.ReadAllText(FilePath));
                return t != null && t.lobby != 0 && DateTime.UtcNow - t.savedUtc < MaxAge ? t : null;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Bad rejoin note: " + e.Message);
                return null;
            }
        }

        /// <summary>On reaching the title screen: if the game closed mid-match last time, head back to that match.</summary>
        public static void TryOnTitle()
        {
            if (!SteamLobby.Ready || SteamLobby.InLobby || SteamLobby.Joining || Match.Active) return;
            var t = Load();
            if (t == null) { Clear(); return; }
            Attempting = new CSteamID(t.lobby);
            Plugin.Log.LogInfo("The game closed mid-match last time; rejoining lobby " + t.lobby);
            Notify.Show("Looks like the game closed during a match. Taking you back to it...", 5f);
            SteamLobby.Join(Attempting);
        }

        /// <summary>Gold saved in earlier rounds, as it was when the game closed (a fresh start has none).</summary>
        public static int SavedGold(CSteamID lobby)
        {
            var t = Load();
            return t != null && t.lobby == lobby.m_SteamID ? t.savings : 0;
        }

        /// <summary>Whether the game closed during this very match (so the inventory on disk is from it).</summary>
        public static bool WasIn(CSteamID lobby)
        {
            var t = Load();
            return t != null && t.lobby == lobby.m_SteamID;
        }

        /// <summary>A join failed: if it was our rejoin, the match is gone, so stop trying.</summary>
        public static void OnJoinFailed(CSteamID lobby, string why)
        {
            if (Attempting != lobby) return;
            Plugin.Log.LogInfo("Couldn't get back to the match: " + why);
            Notify.Show("Couldn't get back to your match. It may have finished without you.", 6f);
            Clear();
        }
    }
}
