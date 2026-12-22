using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>Snapshot of one lobby member, refreshed only when Steam reports a change.</summary>
    internal class Member
    {
        public CSteamID id;
        public string name;
        public bool ready;
        public bool inGame;
    }

    /// <summary>
    /// Thin wrapper over Steam lobbies. Lobby data carries the settings and mod version;
    /// member data carries ready/in-game flags; lobby chat carries small JSON control messages (â‰¤4 KB).
    /// Member state is cached and rebuilt from Steam callbacks, so UI and match code never poll Steam per frame.
    /// </summary>
    internal static class SteamLobby
    {
        public const string DataVersion = "dmv_version";
        public const string DataSettings = "dmv_settings";
        public const string MemberReady = "ready";
        public const string MemberInGame = "ingame";
        public const int MaxMembers = 8;

        public static CSteamID Lobby { get; private set; } = CSteamID.Nil;
        public static bool InLobby => Lobby.IsValid();
        public static CSteamID Me { get; private set; } = CSteamID.Nil;
        public static CSteamID Owner { get; private set; } = CSteamID.Nil;
        public static bool IsHost => InLobby && Owner == Me;
        public static string Status { get; private set; } = "";
        public static LobbySettings Settings { get; private set; } = new LobbySettings();
        public static IReadOnlyList<Member> Members => _members;
        public static bool Ready => SteamManager.Initialized;

        /// <summary>(sender, type, payload). Our own messages are delivered locally, immediately, and not again on echo.</summary>
        public static event Action<CSteamID, string, JObject> MessageReceived;
        /// <summary>Raised after the member snapshot is rebuilt.</summary>
        public static event Action MembersChanged;

        private static readonly List<Member> _members = new List<Member>();
        private static CSteamID _pendingJoin = CSteamID.Nil;
        private static bool _hooked;
        private static CallResult<LobbyCreated_t> _created;
        private static Callback<LobbyEnter_t> _enterCb;
        private static Callback<GameLobbyJoinRequested_t> _joinRequestCb;
        private static Callback<GameRichPresenceJoinRequested_t> _presenceJoinCb;
        private static Callback<LobbyChatMsg_t> _chatCb;
        private static Callback<LobbyChatUpdate_t> _chatUpdateCb;
        private static Callback<LobbyDataUpdate_t> _dataCb;
        private static readonly byte[] Buffer = new byte[4096];

        public static void EnsureHooked()
        {
            if (_hooked || !SteamManager.Initialized) return;
            _hooked = true;
            Me = SteamUser.GetSteamID();
            _created = CallResult<LobbyCreated_t>.Create(OnCreated);
            _enterCb = Callback<LobbyEnter_t>.Create(OnEnter);
            _joinRequestCb = Callback<GameLobbyJoinRequested_t>.Create(r => RequestJoin(r.m_steamIDLobby));
            // "Join Game" from the friends list, driven by our rich presence "connect" string.
            _presenceJoinCb = Callback<GameRichPresenceJoinRequested_t>.Create(r => ParseConnect(r.m_rgchConnect?.Split(' ')));
            _chatCb = Callback<LobbyChatMsg_t>.Create(OnChat);
            _chatUpdateCb = Callback<LobbyChatUpdate_t>.Create(_ => Refresh());
            _dataCb = Callback<LobbyDataUpdate_t>.Create(OnData);

            // Launched from a Steam invite while the game was closed: "+connect_lobby <id>"
            ParseConnect(Environment.GetCommandLineArgs());
        }

        private static void ParseConnect(string[] args)
        {
            if (args == null) return;
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "+connect_lobby" && ulong.TryParse(args[i + 1], out var id))
                    RequestJoin(new CSteamID(id));
        }

        /// <summary>
        /// Rich presence "connect" is what makes Steam show "Invite to Game" / "Join Game" in the friends list.
        /// Advertised while the lobby is open to new players; cleared once a match starts or we leave.
        /// </summary>
        public static void SetJoinable(bool joinable)
        {
            if (!InLobby) return;
            if (IsHost) SteamMatchmaking.SetLobbyJoinable(Lobby, joinable);
            if (joinable) SteamFriends.SetRichPresence("connect", "+connect_lobby " + Lobby.m_SteamID);
            else SteamFriends.SetRichPresence("connect", null);
        }

        /// <summary>Invite accepted. Joins now on the title screen; otherwise waits until the player gets there.</summary>
        private static void RequestJoin(CSteamID lobby)
        {
            if (Match.Active) return;
            _pendingJoin = lobby;
            if (Plugin.Scene == SceneNames.TitleScreen) JoinPending();
            else Notify.Show("Lobby invite received: go back to the title screen to join.", 6f);
        }

        /// <summary>Join a friend's lobby picked from the title-screen list.</summary>
        public static void Join(CSteamID lobby)
        {
            _pendingJoin = lobby;
            JoinPending();
        }

        /// <summary>Called on reaching the title screen.</summary>
        public static void JoinPending()
        {
            if (_pendingJoin == CSteamID.Nil) return;
            var id = _pendingJoin;
            _pendingJoin = CSteamID.Nil;
            if (InLobby) Leave();
            LobbyWindow.Open();
            Status = "Joining lobby...";
            SteamMatchmaking.JoinLobby(id);
        }

        public static void Create()
        {
            EnsureHooked();
            Status = "Creating lobby...";
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, MaxMembers));
        }

        public static void Leave()
        {
            if (InLobby) SteamMatchmaking.LeaveLobby(Lobby);
            if (Ready) SteamFriends.ClearRichPresence();
            Lobby = CSteamID.Nil;
            Status = "";
            Refresh();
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
            if (!InLobby) return;
            SteamMatchmaking.SetLobbyMemberData(Lobby, key, on ? "1" : "0");
            Refresh();
        }

        public static Member Find(CSteamID id) => _members.FirstOrDefault(m => m.id == id);

        public static string Name(CSteamID id) => Find(id)?.name ?? SteamFriends.GetFriendPersonaName(id);

        public static void Send(string type, object payload = null)
        {
            if (!InLobby) return;
            var p = payload == null ? null : payload as JObject ?? JObject.FromObject(payload);
            var env = new JObject { ["t"] = type, ["p"] = p };
            var bytes = Encoding.UTF8.GetBytes(env.ToString(Formatting.None));
            if (bytes.Length > 4000)
            {
                Plugin.Log.LogError($"Lobby message '{type}' too large ({bytes.Length} bytes)");
                return;
            }
            SteamMatchmaking.SendLobbyChatMsg(Lobby, bytes, bytes.Length);
            Dispatch(Me, type, p);
        }

        private static void Refresh()
        {
            _members.Clear();
            if (InLobby)
            {
                Owner = SteamMatchmaking.GetLobbyOwner(Lobby);
                int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
                for (int i = 0; i < n; i++)
                {
                    var id = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                    _members.Add(new Member
                    {
                        id = id,
                        name = SteamFriends.GetFriendPersonaName(id),
                        ready = SteamMatchmaking.GetLobbyMemberData(Lobby, id, MemberReady) == "1",
                        inGame = SteamMatchmaking.GetLobbyMemberData(Lobby, id, MemberInGame) == "1",
                    });
                }
            }
            else Owner = CSteamID.Nil;
            MembersChanged?.Invoke();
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
            SteamFriends.SetRichPresence("connect", "+connect_lobby " + id.m_SteamID);
            ReadSettings();
            SetMemberFlag(MemberReady, false);
            SetMemberFlag(MemberInGame, false);
            Plugin.Log.LogInfo($"Entered lobby {id} as {(weAreOwner ? "host" : "guest")}");
            Refresh();
        }

        private static void OnData(LobbyDataUpdate_t r)
        {
            if (!InLobby || r.m_ulSteamIDLobby != Lobby.m_SteamID) return;
            if (r.m_ulSteamIDMember == r.m_ulSteamIDLobby) ReadSettings();
            Refresh();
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
            if (len <= 0 || sender == Me) return; // own messages were already dispatched locally in Send
            try
            {
                var env = JObject.Parse(Encoding.UTF8.GetString(Buffer, 0, len).TrimEnd('\0'));
                Dispatch(sender, (string)env["t"], env["p"] as JObject);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Bad lobby message: " + e.Message);
            }
        }

        private static void Dispatch(CSteamID sender, string type, JObject p)
        {
            try { MessageReceived?.Invoke(sender, type, p); }
            catch (Exception e) { Plugin.Log.LogError($"Handling '{type}' failed: {e}"); }
        }
    }
}
