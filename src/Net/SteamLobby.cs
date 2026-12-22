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
        public bool objectiveBonus = true;  // +1 point to each player whose dress meets every must-have
        public float difficulty = 0.5f;     // used when the setter shuffles the brief
        public int laps = 1;                // times around the table: each player sets this many briefs

        public LobbySettings Clone() => (LobbySettings)MemberwiseClone();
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
    /// member data carries ready/in-game flags; lobby chat carries small JSON control messages (≤4 KB).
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
        /// <summary>Last create/join progress or error, shown in the menu.</summary>
        public static string Status
        {
            get => _status;
            private set { _status = value; Changed?.Invoke(); }
        }
        public static LobbySettings Settings { get; private set; } = new LobbySettings();
        public static IReadOnlyList<Member> Members => _members;
        public static bool Ready => SteamManager.Initialized;

        /// <summary>(sender, type, payload). Our own messages are delivered locally, immediately, and not again on echo.</summary>
        public static event Action<CSteamID, string, JObject> MessageReceived;
        /// <summary>Raised whenever anything the menus show changes: members, settings, status, host.</summary>
        public static event Action Changed;
        /// <summary>Raised when Steam hands the lobby to a different host (the old one left), with the old host.</summary>
        public static event Action<CSteamID> OwnerChanged;

        private static readonly List<Member> _members = new List<Member>();
        private static CSteamID _pendingJoin = CSteamID.Nil;
        private static bool _hooked;
        private static string _status = "";
        private static bool? _advertised; // what SyncPresence last told Steam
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
        /// Derived, not set piecemeal: open to joiners while we're in a lobby and no match is running.
        /// Called after every lobby change and when a match starts or ends.
        /// </summary>
        public static void SyncPresence()
        {
            if (!Ready) return;
            bool joinable = InLobby && !Match.Active;
            if (_advertised == joinable) return;
            _advertised = joinable;
            if (IsHost) SteamMatchmaking.SetLobbyJoinable(Lobby, joinable);
            SteamFriends.SetRichPresence("connect", joinable ? "+connect_lobby " + Lobby.m_SteamID : null);
        }

        /// <summary>Invite accepted. Joins now on the title screen; otherwise waits until the player gets there.</summary>
        private static void RequestJoin(CSteamID lobby)
        {
            if (Match.Active) return;
            _pendingJoin = lobby;
            if (Plugin.Scene == SceneNames.TitleScreen) JoinPending();
            else Notify.Show("A friend invited you! Head back to the title screen to join them.", 6f);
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
            Status = "Pulling up a chair...";
            SteamMatchmaking.JoinLobby(id);
        }

        public static void Create()
        {
            EnsureHooked();
            Status = "Setting up the table...";
            _created.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, MaxMembers));
        }

        public static void Leave()
        {
            if (InLobby) SteamMatchmaking.LeaveLobby(Lobby);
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
            Changed?.Invoke();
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
            var oldOwner = Owner;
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
            SyncPresence();
            if (oldOwner.IsValid() && Owner.IsValid() && Owner != oldOwner) OwnerChanged?.Invoke(oldOwner);
            Changed?.Invoke();
        }

        private static void OnCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (ioFailure || r.m_eResult != EResult.k_EResultOK)
            {
                Status = $"Couldn't start a circle ({r.m_eResult})";
                Plugin.Log.LogError(Status);
                return;
            }
            var id = new CSteamID(r.m_ulSteamIDLobby);
            SteamMatchmaking.SetLobbyData(id, DataVersion, Plugin.Version);
            SteamMatchmaking.SetLobbyData(id, DataSettings, JsonConvert.SerializeObject(Settings));
            Plugin.Log.LogInfo("Lobby created " + id);
        }

        private static void OnEnter(LobbyEnter_t r)
        {
            var id = new CSteamID(r.m_ulSteamIDLobby);
            if (r.m_EChatRoomEnterResponse != (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                var why = (EChatRoomEnterResponse)r.m_EChatRoomEnterResponse;
                // Circles close their doors while a match runs (and when all eight chairs are taken).
                Status = why == EChatRoomEnterResponse.k_EChatRoomEnterResponseNotAllowed || why == EChatRoomEnterResponse.k_EChatRoomEnterResponseFull
                    ? "That circle is full or mid-match. Try again once their match is over."
                    : $"Couldn't join that circle ({why})";
                return;
            }

            string hostVersion = SteamMatchmaking.GetLobbyData(id, DataVersion);
            bool weAreOwner = SteamMatchmaking.GetLobbyOwner(id) == Me;
            if (!weAreOwner && !string.IsNullOrEmpty(hostVersion) && hostVersion != Plugin.Version)
            {
                SteamMatchmaking.LeaveLobby(id);
                Status = $"The host is on v{hostVersion} and you're on v{Plugin.Version}. You both need the same version to sew together." +
                         (Updater.IsNewer(hostVersion) ? " Update from \"Join a friend's circle\"." : "");
                Notify.Show(Status, 6f);
                return;
            }

            Lobby = id;
            Status = "";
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
