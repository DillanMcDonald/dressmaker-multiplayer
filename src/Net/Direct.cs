using System;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Steamworks;

namespace DressmakerVersus.Net
{
    /// <summary>
    /// JSON messages to one player, peer to peer over Steam (lobby chat goes to everyone and caps at 4 KB;
    /// a match catch-up for a returning player can be bigger). Sessions are accepted in PhotoShare.
    /// </summary>
    internal static class Direct
    {
        private const int Channel = 8;
        private static readonly IntPtr[] Inbox = new IntPtr[16];

        /// <summary>(sender, type, payload) for each message that arrives from someone at the table.</summary>
        public static event Action<CSteamID, string, JObject> Received;

        public static void Send(CSteamID to, string type, JObject payload)
        {
            var env = new JObject { ["t"] = type, ["p"] = payload };
            var data = Encoding.UTF8.GetBytes(env.ToString(Formatting.None));
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var id = new SteamNetworkingIdentity();
                id.SetSteamID(to);
                var result = SteamNetworkingMessages.SendMessageToUser(ref id, handle.AddrOfPinnedObject(), (uint)data.Length,
                    Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, Channel);
                if (result != EResult.k_EResultOK) Plugin.Log.LogWarning($"Direct '{type}' to {SteamLobby.Name(to)} failed: {result}");
                else Plugin.Log.LogInfo($"Sent '{type}' to {SteamLobby.Name(to)} ({data.Length / 1024} KB)");
            }
            finally { handle.Free(); }
        }

        /// <summary>Called every frame, after PhotoShare has hooked the session requests.</summary>
        public static void Poll()
        {
            if (!PhotoShare.Hooked) return;
            int n = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, Inbox, Inbox.Length);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    var msg = SteamNetworkingMessage_t.FromIntPtr(Inbox[i]);
                    var sender = msg.m_identityPeer.GetSteamID();
                    if (msg.m_cbSize <= 0 || SteamLobby.Find(sender) == null) continue;
                    var bytes = new byte[msg.m_cbSize];
                    Marshal.Copy(msg.m_pData, bytes, 0, bytes.Length);
                    var env = JObject.Parse(Encoding.UTF8.GetString(bytes));
                    Received?.Invoke(sender, (string)env["t"], env["p"] as JObject);
                }
                catch (Exception e) { Plugin.Log.LogError("Bad direct message: " + e); }
                finally { SteamNetworkingMessage_t.Release(Inbox[i]); }
            }
        }
    }
}
