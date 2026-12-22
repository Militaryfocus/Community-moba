using System;
using UnityEngine;

namespace Rubezh.Preview
{
    // Direct-distribution QA updates are only presented in the lobby; matches
    // and training remain fully usable without an internet connection.
    public sealed partial class SkirmishView
    {
        public TextAsset arenaUpdateChannel;
        private void DrawClientUpdate(Rect safe, float s)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Application.identifier != "ru.moblg.arena.unityqa" || arenaUpdateChannel == null) return;
            if (Time.realtimeSinceStartup >= updatePollAt && Event.current.type == EventType.Repaint)
            {
                updatePollAt = Time.realtimeSinceStartup + .5f;
                try
                {
                    if (updateJava == null)
                        updateJava = new AndroidJavaClass("ru.moblg.arena.updater.ArenaUpdater");
                    if (!initialUpdateCheck)
                    {
                        initialUpdateCheck = true;
                        CallUpdateActivity("check", false, arenaUpdateChannel.text.Trim());
                    }
                    var result = updateJava.CallStatic<string>("snapshot");
                    var parts = result.Split(';');
                    if (parts.Length == 3 && int.TryParse(parts[2], out var percent))
                    {
                        updateState = parts[0];
                        updateVersion = parts[1];
                        updateProgress = Mathf.Clamp(percent, 0, 100);
                    }
                }
                catch (Exception e)
                {
                    updateState = "UNAVAILABLE";
                    if (!updateBridgeFailed) Debug.LogWarning("Arena update bridge unavailable: " + e.GetType().Name);
                    updateBridgeFailed = true;
                }
            }

            float x = safe.x + safe.width * .56f;
            float w = safe.xMax - x - 36f * s;
            float y = safe.yMax - 134f * s;
            var panel = new Rect(x, y, w, 100f * s);
            BattleHud.Fill(panel, new Color(.023f, .048f, .064f, .9f));
            var title = Label("UNITY_UPDATE_VERSION") + " " + Application.version;
            var action = "UNITY_UPDATE_CHECK";
            string method = "check";
            bool busy = false;
            switch (updateState)
            {
                case "AVAILABLE":
                    title = Label("UNITY_UPDATE_AVAILABLE") + " " + updateVersion;
                    action = "UNITY_UPDATE_DOWNLOAD";
                    method = "download";
                    break;
                case "CHECKING": title = Label("UNITY_UPDATE_CHECKING"); busy = true; break;
                case "DOWNLOADING":
                    title = Label("UNITY_UPDATE_LOADING") + " " + updateProgress + "%";
                    busy = true;
                    break;
                case "VERIFYING": title = Label("UNITY_UPDATE_VERIFY"); busy = true; break;
                case "READY":
                    title = Label("UNITY_UPDATE_AVAILABLE") + " " + updateVersion;
                    action = "UNITY_UPDATE_INSTALL"; method = "install"; break;
                case "PERMISSION":
                    title = Label("UNITY_UPDATE_PERMISSION");
                    action = "UNITY_UPDATE_INSTALL"; method = "install"; break;
                case "CONFIRM":
                    title = Label("UNITY_UPDATE_CONFIRM");
                    action = "UNITY_UPDATE_INSTALL"; method = "confirm"; break;
                case "INSTALLING":
                case "WAITING": title = Label("UNITY_UPDATE_INSTALLING"); busy = true; break;
                case "CURRENT": title = Label("UNITY_UPDATE_CURRENT") + " " + Application.version; break;
                case "FAILED":
                case "UNAVAILABLE": title = Label("UNITY_UPDATE_UNAVAILABLE"); break;
            }
            LobbyText(new Rect(x + 12f * s, y + 5f * s, w - 24f * s, 40f * s),
                title, 18f, s, LobbyCream, true);
            if (busy) return;
            if (LobbyButton(new Rect(x + 12f * s, y + 45f * s, w - 24f * s, 44f * s),
                Label(action), 18f, s, updateState == "AVAILABLE" || updateState == "READY"))
            {
                try
                {
                    if (updateJava == null)
                        updateJava = new AndroidJavaClass("ru.moblg.arena.updater.ArenaUpdater");
                    if (method == "check") CallUpdateActivity(method, true, arenaUpdateChannel.text.Trim());
                    else CallUpdateActivity(method);
                    updatePollAt = 0f;
                }
                catch (Exception e)
                {
                    updateState = "UNAVAILABLE";
                    if (!updateBridgeFailed) Debug.LogWarning("Arena updater unavailable: " + e.GetType().Name);
                    updateBridgeFailed = true;
                }
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaClass updateJava;
        private bool initialUpdateCheck, updateBridgeFailed;
        private float updatePollAt;
        private string updateState = "IDLE", updateVersion = "";
        private int updateProgress;

        private void CallUpdateActivity(string method, params object[] arguments)
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                var values = new object[arguments.Length + 1];
                values[0] = activity;
                Array.Copy(arguments, 0, values, 1, arguments.Length);
                updateJava.CallStatic(method, values);
            }
        }
#endif
    }
}
