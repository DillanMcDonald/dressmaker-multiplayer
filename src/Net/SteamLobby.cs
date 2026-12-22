using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Steamworks;

namespace DressmakerVersus.Net
{
    /// <summary>Settings the host tunes in the lobby. Stored as lobby data so every member sees them.</summary>
    public class LobbySettings
    {
        public int costCap = 400;
        public int timeLimitMinutes = 15;   // 0 = no timer
        public bool objectiveBonus = true;  // +1 point to each designer who meets every objective
        public bool judgeCanChange = true;  // judge may change cost/time for their round
        public float difficulty = 0.5f;     // used when the judge randomizes objectives
    }

    /// <summary>
    /// Thin wrapper over Steam lobbies. Lobby data carries the settings and mod version;
    /// member data carries ready/in-game flags; lobby chat carries small JSON control messages (≤4 KB).
    /// </summary>
    internal static class SteamLobby
    {
        public const string DataVersion = "dmv_version";
        public const string DataSettings = "dmv_settings";
        public const string MemberReady = "ready";
        public const string MemberInGame = "ingame";
        private const int MaxMembers = 8;

        public static CSteamID Lobby { get; private set; } = CSteamID.Nil;
        public static bool InLobby => Lobby.IsValid() && Lobby != CSteamID.Nil;
        public static bool IsHost => InLobby && SteamMatchmaking.GetLobbyOwner(Lobby) == Me;
        public static CSteamID Me => SteamUser.GetSteamID();
        public static string Status { get; private set; } = "";
        public static LobbySettings Settings { get; private set; } = new LobbySettings();

        /// <summary>(sender, type, payload)</summary>
        public static event Action<CSteamID, string, JObject> MessageReceived;
        public static event Action LobbyEntered;
        public static event Action MembersChanged;

        private static bool _hooked;
        private static CallResult<LobbyCreated_t> _created;
        private static CallResult<LobbyEnter_t> _joined;
        private static Callback<LobbyEnter_t> _enterCb;
        private static Callback<GameLobbyJoinRequested_t> _joinRequestCb;
        private static Callback<LobbyChatMsg_t> _chatCb;
        private static Callback<LobbyChatUpdate_t> _chatUpdateCb;
        private static Callback<LobbyDataUpdate_t> _dataCb;
        private static readonly byte[] Buffer = new byte[4096];

        /// <summary>Lobby the player asked to join (invite / command line) before reaching the title screen.</summary>
        public static CSteamID PendingJoin = CSteamID.Nil;

        public static bool Ready => SteamManager.Initialized;

        public static void EnsureHooked()
        {
            if (_hooked || !SteamManager.Initialized) return;
            _hooked = true;
            _created = CallResult<LobbyCreated_t>.Create(OnCreated);
            _joined = CallResult<LobbyEnter_t>.Create((r, io) => OnEnter(r));
            _enterCb = Callback<LobbyEnter_t>.Create(OnEnter);
            _joinRequestCb = Callback<GameLobbyJoinRequested_t>.Create(r => PendingJoin = r.m_steamIDLobby);
            _chatCb = Callback<LobbyChatMsg_t>.Create(OnChat);
            _chatUpdateCb = Callback<LobbyChatUpdate_t>.Create(_ => MembersChanged?.Invoke());
            _dataCb = Callback<LobbyDataUpdate_t>.Create(OnData);

            // Launched from a Steam invite while the game was closed: "+connect_lobby <id>"
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out var id))
                    PendingJoin = new CSteamID(id);
        }

        public static void Create()
        {
            EnsureHooked();
            Status = "Creating lobby...";
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, MaxMembers));
        }

        public static void Join(CSteamID lobby)
        {
            EnsureHooked();
            Status = "Joining lobby...";
            _joined.Set(SteamMatchmaking.JoinLobby(lobby));
        }

        public static void Leave()
        {
            if (InLobby) SteamMatchmaking.LeaveLobby(Lobby);
            Lobby = CSteamID.Nil;
            Status = "";
        }

        public static void Invite()
        {
            if (InLobby) SteamFriends.ActivateGameOverlayInviteDialog(Lobby);
        }

        public static void PushSettings(LobbySettings s)
        {
            Settings = s;
            if (IsHost) SteamMatchmaking.SetLobbyData(Lobby, DataSettings, JsonConvert.SerializeObject(s));
        }

        public static void SetMemberFlag(string key, bool on)
        {
            if (InLobby) SteamMatchmaking.SetLobbyMemberData(Lobby, key, on ? "1" : "0");
        }

        public static bool GetMemberFlag(CSteamID member, string key) =>
            InLobby && SteamMatchmaking.GetLobbyMemberData(Lobby, member, key) == "1";

        public static List<CSteamID> Members()
        {
            var list = new List<CSteamID>();
            if (!InLobby) return list;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++) list.Add(SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i));
            return list;
        }

        public static string Name(CSteamID id) => SteamFriends.GetFriendPersonaName(id);

        public static void Send(string type, object payload = null)
        {
            if (!InLobby) return;
            var env = new JObject { ["t"] = type, ["p"] = payload == null ? null : JToken.FromObject(payload) };
            var bytes = Encoding.UTF8.GetBytes(env.ToString(Formatting.None));
            if (bytes.Length > 4000)
            {
                Plugin.Log.LogError($"Lobby message '{type}' too large ({bytes.Length} bytes)");
                return;
            }
            SteamMatchmaking.SendLobbyChatMsg(Lobby, bytes, bytes.Length);
        }

        private static void OnCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                Status = $"Could not create lobby ({r.m_eResult})";
                Plugin.Log.LogError(Status);
                return;
            }
            var id = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(id, DataVersion, Plugin.Version);
            SteamMatchmaking.SetLobbyData(id, DataSettings, JsonConvert.SerializeObject(Settings));
            SteamMatchmaking.SetLobbyJoinable(id, true);
            Plugin.Log.LogInfo("Lobby created " + id);
        }

        private static void OnEnter(LobbyEnter_t r)
        {
            var id = new CSteamID(r.m_ulSteamIDLobby);
            if (Lobby == id) return; // both the CallResult and the Callback fire
            if (r.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                Status = $"Could not join lobby ({(EChatRoomEnterResponse)r.m_EChatRoomEnterResponse})";
                return;
            }

            string hostVersion = SteamMatchmaking.GetLobbyData(id, DataVersion);
            bool weAreOwner = SteamMatchmaking.GetLobbyOwner(id) == Me;
            if (!weAreOwner && !string.IsNullOrEmpty(hostVersion) && hostVersion != Plugin.Version)
            {
                SteamMatchmaking.LeaveLobby(id);
                Status = $"Version mismatch: host has {hostVersion}, you have {Plugin.Version}";
                Notify.Show(Status, 6f);
                return;
            }

            Lobby = id;
            Status = "";
            ReadSettings();
            SetMemberFlag(MemberReady, false);
            SetMemberFlag(MemberInGame, false);
            Plugin.Log.LogInfo($"Entered lobby {id} as {(weAreOwner ? "host" : "guest")}");
            LobbyEntered?.Invoke();
            MembersChanged?.Invoke();
        }

        private static void OnData(LobbyDataUpdate_t r)
        {
            if (!InLobby || r.m_ulSteamIDLobby != Lobby.m_SteamID) return;
            if (r.m_ulSteamIDMember == r.m_ulSteamIDLobby) ReadSettings();
            MembersChanged?.Invoke();
        }

        private static void ReadSettings()
        {
            var json = SteamMatchmaking.GetLobbyData(Lobby, DataSettings);
            if (string.IsNullOrEmpty(json)) return;
            try { Settings = JsonConvert.DeserializeObject<LobbySettings>(json) ?? Settings; }
            catch (Exception e) { Plugin.Log.LogWarning("Bad lobby settings: " + e.Message); }
        }

        private static void OnChat(LobbyChatMsg_t r)
        {
            if (!InLobby || r.m_ulSteamIDLobby != Lobby.m_SteamID) return;
            int len = SteamMatchmaking.GetLobbyChatEntry(Lobby, (int)r.m_iChatID, out var sender, Buffer, Buffer.Length, out _);
            if (len <= 0) return;
            try
            {
                var env = JObject.Parse(Encoding.UTF8.GetString(Buffer, 0, len).TrimEnd('\0'));
                MessageReceived?.Invoke(sender, (string)env["t"], env["p"] as JObject);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Bad lobby message: " + e.Message);
            }
        }
    }
}
