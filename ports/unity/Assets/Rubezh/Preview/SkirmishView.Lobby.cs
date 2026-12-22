using System;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed partial class SkirmishView
    {
        public TextAsset lobbyTexts;
        private bool lobbyPicking;
        private int lobbyChoice;
        private GameObject lobbyActor;
        private static Texture2D lobbyShade, lobbyGold, lobbyGoldDown, lobbyInk, lobbyChosen, lobbyHover;
        private static readonly Color LobbyCream = new Color(.97f, .93f, .83f);
        private static readonly Color LobbyQuiet = new Color(.72f, .80f, .81f);

        private void SetLobbyCamera(bool picker)
        {
            if (battleCamera == null) return;
            if (!picker)
            {
                var at = new Vector3(12.5f, 19.5f, -23.5f);
                battleCamera.transform.SetPositionAndRotation(at,
                    Quaternion.LookRotation(new Vector3(-3.5f, .9f, -1.5f) - at));
                battleCamera.fieldOfView = 44f;
                return;
            }

            var subject = new Vector3(0f, 1.03f, -11.9f);
            var view = new Vector3(1.05f, 1.16f, -4.7f);
            var facing = Quaternion.LookRotation(-view);
            float aspect = Mathf.Max(1f, battleCamera.aspect);
            var shift = (facing * Vector3.right) * (.44f * view.magnitude * Mathf.Tan(17f * Mathf.Deg2Rad) * aspect);
            battleCamera.transform.SetPositionAndRotation(subject + view - shift, facing);
            battleCamera.fieldOfView = 34f;
        }

        private void EndLobbyPreview()
        {
            if (lobbyActor != null)
            {
                lobbyActor.SetActive(false);
                Destroy(lobbyActor);
                lobbyActor = null;
            }
            if (battleCamera != null) battleCamera.fieldOfView = 36f;
        }

        private void PickLobbyHero(int choice)
        {
            if (lobbyActor != null)
            {
                lobbyActor.SetActive(false);
                Destroy(lobbyActor);
            }
            lobbyChoice = choice;
            lobbyActor = Instantiate(avatars[selectorSlots[choice]], transform);
            lobbyActor.transform.SetPositionAndRotation(new Vector3(0f, .02f, -11.9f),
                Quaternion.LookRotation(new Vector3(.20f, 0f, -1f)));
            var anim = lobbyActor.GetComponentInChildren<Animation>(true);
            if (anim != null && anim.GetClip("idle") != null)
            {
                anim.Stop();
                anim["idle"].wrapMode = WrapMode.Loop;
                anim.Play("idle");
            }
        }

        private void ShowLobbyPicker(bool story)
        {
            lobbyPicking = true;
            pickStory = story;
            SetLobbyCamera(true);
            int first = Array.FindIndex(selectorSlots, x => heroKits[x].id == "ratibor");
            PickLobbyHero(first >= 0 ? first : 0);
        }

        private void ReturnToLobby()
        {
            EndLobbyPreview();
            lobbyPicking = false;
            pickStory = false;
            SetLobbyCamera(false);
        }

        private void DrawLobby()
        {
            if (selectorSlots == null || selectorSlots.Length == 0) return;
            PrepareLobbySkin();
            var safe = BattleHud.SafeArea;
            float s = Mathf.Min(safe.height / 720f, safe.width / 1060f);
            float left = safe.x + 52f * s;
            float top = safe.y + 44f * s;
            float width = Mathf.Min(safe.width * .48f - 52f * s, 530f * s);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), lobbyShade, ScaleMode.StretchToFill);
            if (!lobbyPicking)
            {
                DrawClientUpdate(safe, s);
                var name = new Rect(left, top + 64 * s, width, 142 * s);
                LobbyText(name, Label("UNITY_LOBBY_NAME"), 64, s, LobbyCream, true);
                LobbyText(new Rect(left, name.yMax, width, 49 * s), Label("UNITY_LOBBY_MODE"), 23, s, LobbyQuiet);
                BattleHud.Fill(new Rect(left, top + 49 * s, 78 * s, 3 * s), BattleHud.Amber);

                float y = top + 278 * s;
                if (LobbyButton(new Rect(left, y, width, 72 * s), Label("UNITY_LOBBY_PLAY"), 28, s, true))
                {
                    ShowLobbyPicker(false);
                    return;
                }
                y += 86 * s;
                if (LobbyButton(new Rect(left, y, width, 53 * s), Label("UNITY_LOBBY_STORY"), 22, s))
                {
                    ShowLobbyPicker(true);
                    return;
                }
                y += 64 * s;
                if (LobbyButton(new Rect(left, y, width, 53 * s), Label("UNITY_LOBBY_PROLOGUE"), 22, s))
                {
                    BeginAcademy(true);
                    return;
                }
                y += 64 * s;
                if (LobbyButton(new Rect(left, y, width, 53 * s), Label("ACADEMY_TITLE"), 22, s))
                    BeginAcademy();
                return;
            }

            if (LobbyButton(new Rect(left, top, 128 * s, 45 * s), Label("HERO_SELECT_BACK"), 19, s))
            {
                ReturnToLobby();
                return;
            }

            LobbyText(new Rect(left, top + 53 * s, width, 63 * s), Label("HERO_SELECT_TITLE"), 36, s, LobbyCream, true);
            LobbyText(new Rect(left, top + 121 * s, width, 48 * s),
                Label(pickStory ? "STORY_MATCH_CHAPTER" : "UNITY_LOBBY_MODE"), 20, s, LobbyQuiet);

            float gap = 9f * s;
            float cell = (width - 2 * gap) / 3;
            float gridY = top + 181 * s;
            float stride = 84 * s;
            for (int i = 0; i < selectorSlots.Length; i++)
            {
                var card = new Rect(left + (i % 3) * (cell + gap), gridY + (i / 3) * stride, cell, 75 * s);
                if (LobbyButton(card, selectorNames[i], 20, s, chosen: i == lobbyChoice) && i != lobbyChoice)
                    PickLobbyHero(i);
            }
            int selected = selectorSlots[lobbyChoice];
            var role = heroStats[selected].role.ToUpperInvariant();
            var accent = BattleHud.Amber;
            if (ColorUtility.TryParseHtmlString(heroStats[selected].color, out var authored))
                accent = Color.Lerp(authored, Color.white, .34f);
            float infoX = safe.x + safe.width * .56f;
            float infoW = safe.xMax - infoX - 36 * s;
            float infoY = safe.yMax - 186 * s;
            var info = new Rect(infoX, infoY, infoW, 152 * s);
            BattleHud.Fill(info, new Color(.023f, .048f, .064f, .94f));
            BattleHud.Fill(new Rect(infoX, infoY, 3f * s, info.height), accent);
            LobbyText(new Rect(infoX + 16 * s, infoY + 9 * s, infoW - 32 * s, 45 * s), selectorNames[lobbyChoice], 31, s, LobbyCream, true);
            LobbyText(new Rect(infoX + 16 * s, infoY + 55 * s, infoW - 32 * s, 28 * s), Label("ROLE_" + role), 21, s, accent, true);
            LobbyText(new Rect(infoX + 16 * s, infoY + 86 * s, infoW - 32 * s, 54 * s), Label("UNITY_LOBBY_" + role), 19, s, LobbyQuiet);
            var play = new Rect(left, safe.yMax - 115 * s, width, 68 * s);
            if (LobbyButton(play, Label("HERO_SELECT_START"), 26, s, true))
            {
                storyMatch = pickStory;
                EndLobbyPreview();
                BeginMatch(selected);
            }
        }

        private static void LobbyText(Rect rect, string value, float font, float scale, Color color, bool bold = false)
        {
            if (Event.current.type != EventType.Repaint) return;
            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleLeft,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                fontSize = Mathf.Max(10, Mathf.RoundToInt(font * scale)),
                padding = new RectOffset(0, 0, 0, 0),
                wordWrap = true, clipping = TextClipping.Clip
            };
            style.normal.textColor = color;
            GUI.Label(rect, value, style);
        }

        private static bool LobbyButton(Rect rect, string value, float font, float scale,
            bool primary = false, bool chosen = false)
        {
            var style = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold,
                fontSize = Mathf.Max(10, Mathf.RoundToInt(font * scale)),
                padding = new RectOffset(6, 6, 1, 1), border = new RectOffset(),
                wordWrap = true, clipping = TextClipping.Clip
            };
            style.normal.background = primary ? lobbyGold : chosen ? lobbyChosen : lobbyInk;
            style.hover.background = primary ? lobbyGoldDown : lobbyHover;
            style.active.background = primary ? lobbyGoldDown : lobbyChosen;
            style.focused.background = style.normal.background;
            var text = primary ? new Color(.13f, .076f, .032f) : LobbyCream;
            style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = text;
            bool clicked = GUI.Button(rect, value, style);
            var border = primary ? new Color(1f, .86f, .57f) : chosen ? BattleHud.Amber : new Color(.25f, .42f, .44f, .94f);
            BattleHud.Fill(new Rect(rect.x, rect.y, rect.width, Mathf.Max(1, scale)), border);
            return clicked;
        }

        private static Texture2D LobbyTexture(Color start, Color end, bool horizontal)
        {
            const int count = 64;
            var tex = new Texture2D(horizontal ? count : 1, horizontal ? 1 : count, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / (count - 1);
                tex.SetPixel(horizontal ? i : 0, horizontal ? 0 : i, Color.Lerp(start, end, t));
            }
            tex.Apply(false, true);
            return tex;
        }

        private static void PrepareLobbySkin()
        {
            if (lobbyShade != null) return;
            lobbyShade = LobbyTexture(new Color(.016f, .033f, .05f, .99f), new Color(.016f, .025f, .034f, .12f), true);
            lobbyGold = LobbyTexture(new Color(.70f, .40f, .17f), new Color(.99f, .82f, .51f), false);
            lobbyGoldDown = LobbyTexture(new Color(.82f, .50f, .23f), new Color(1f, .87f, .63f), false);
            lobbyInk = LobbyTexture(new Color(.051f, .096f, .112f, .96f), new Color(.098f, .17f, .18f, .93f), false);
            lobbyHover = LobbyTexture(new Color(.10f, .19f, .21f, .98f), new Color(.16f, .29f, .28f), false);
            lobbyChosen = LobbyTexture(new Color(.25f, .17f, .092f), new Color(.37f, .27f, .14f), false);
        }
    }
}
