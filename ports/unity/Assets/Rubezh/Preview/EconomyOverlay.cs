#nullable enable
using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    // Match-local HUD, deliberately separate from economy permissions and combat input.
    internal sealed class EconomyOverlay
    {
        private bool shopOpened;
        private uint feedbackUntil;
        private string feedback = "";
        private Vector2 scroll;
        private static Rect ShopButton(float scale)
        {
            Rect safe = BattleHud.SafeArea;
            return new Rect(safe.xMax - 164 * scale, safe.y + 12 * scale,
                148 * scale, 48 * scale);
        }
        private static Rect ShopPanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 550 * scale);
            float height = Mathf.Min(safe.height - 44 * scale, 430 * scale);
            return new Rect(safe.center.x - width * .5f, Screen.height - safe.center.y - height * .5f, width, height);
        }
        private static Rect UpgradePanel(float scale)
        {
            Rect safe = Screen.safeArea;
            float width = Mathf.Min(safe.width - 24 * scale, 320 * scale);
            return new Rect(safe.xMax - width - 12 * scale, Screen.height - safe.yMax + 70 * scale, width, 108 * scale);
        }

        public bool BlocksPoint(Vector2 guiPoint, float scale, OfflineSkirmish sim, int player)
        {
            if (sim.Ended) return false;
            if (sim.Economy?.Enabled == true && (ShopButton(scale).Contains(guiPoint) || (shopOpened && ShopPanel(scale).Contains(guiPoint)))) return true;
            return !shopOpened && sim.Upgrades?.Pending(player) != null && UpgradePanel(scale).Contains(guiPoint);
        }

        public void Draw(float scale, OfflineSkirmish sim, int player, Func<string, string> label, IReadOnlyList<string> skillNames)
        {
            if (sim.Ended) { shopOpened = false; return; }
            if (sim.Economy?.Enabled == true)
            {
                var money = label("BATTLE_SHOP_GOLD").Replace("%d", sim.Economy.Gold(player).ToString());
                var purse=ShopButton(scale);
                BattleHud.Purse(purse,label("BATTLE_SHOP"),money,shopOpened);
                if (GUI.Button(purse,GUIContent.none,GUIStyle.none))
                {
                    shopOpened = !shopOpened;
                    feedbackUntil = 0;
                    scroll = Vector2.zero;
                }
                if (shopOpened) DrawShop(scale, sim, player, label, sim.Economy);
            }
            if (!shopOpened && sim.Upgrades?.Pending(player) is SkillUpgradeState.Offer offer)
                DrawUpgrade(scale, sim, player, offer, label, skillNames);
        }

        private void DrawShop(float scale, OfflineSkirmish sim, int player, Func<string, string> label, MatchEconomy economy)
        {
            var panel = ShopPanel(scale);
            GUI.Box(panel, label("BATTLE_EQUIPMENT"));
            var inset = 12 * scale;
            var innerWidth = panel.width - 2 * inset;
            var badgeWidth = innerWidth / Math.Max(1, economy.SlotCount);
            for (int slot = 0; slot < economy.SlotCount; slot++)
            {
                int id = economy.EquipmentAt(player, slot);
                string name = "•";
                if (id > 0)
                    foreach (var item in economy.Items)
                        if (item.id == id) { name = ItemName(label, item); break; }
                GUI.Box(new Rect(panel.x + inset + slot * badgeWidth, panel.y + 32 * scale, badgeWidth, 32 * scale), name);
            }

            var available = sim.CanShop(player);
            var view = new Rect(panel.x + inset, panel.y + 72 * scale, innerWidth, panel.height - 142 * scale);
            float row = 52 * scale;
            var content = new Rect(0, 0, view.width - 22 * scale, Math.Max(view.height, row * economy.Items.Count));
            scroll = GUI.BeginScrollView(view, scroll, content, false, true);
            var prev = GUI.enabled;
            for (int i = 0; i < economy.Items.Count; i++)
            {
                var item = economy.Items[i];
                GUI.enabled = prev && available && economy.CanPurchase(player, item.id);
                if (GUI.Button(new Rect(0, i * row, content.width, row - 4 * scale),
                    ItemName(label, item) + "  ·  " + label("BATTLE_SHOP_GOLD").Replace("%d", item.price.ToString()) + "\n" + Stats(label, item)))
                {
                    feedback = label(sim.TryBuyItem(player, item.id) ? "BATTLE_SHOP_BOUGHT" : "BATTLE_SHOP_REJECTED");
                    feedbackUntil = sim.TickIndex + MatchMotion.TickRate * 2;
                }
            }
            GUI.enabled = prev;
            GUI.EndScrollView();
            var status = sim.TickIndex < feedbackUntil ? feedback : !available ? label("BATTLE_SHOP_AT_BASE") : "";
            GUI.Label(new Rect(panel.x + inset, panel.yMax - 66 * scale, innerWidth, 25 * scale), status);
            if (GUI.Button(new Rect(panel.x + inset, panel.yMax - 40 * scale, innerWidth, 32 * scale), label("BATTLE_SHOP_CLOSE")))
                shopOpened = false;
        }

        private static void DrawUpgrade(float scale, OfflineSkirmish sim, int player, SkillUpgradeState.Offer offer,
            Func<string, string> label, IReadOnlyList<string> skillNames)
        {
            var panel = UpgradePanel(scale);
            var skill = offer.Slot < skillNames.Count ? skillNames[offer.Slot] : label("BATTLE_UPGRADE_SKILL");
            var seconds = (int)Math.Ceiling((offer.Until - sim.TickIndex) / (double)MatchMotion.TickRate);
            GUI.Box(panel, label("BATTLE_UPGRADE_OFFER").Replace("%s", skill).Replace("%d", seconds.ToString()));
            var width = (panel.width - 28 * scale) * .5f;
            if (GUI.Button(new Rect(panel.x + 10 * scale, panel.y + 45 * scale, width, 48 * scale), label("BATTLE_UPGRADE_POWER_SHORT")))
                sim.ChooseUpgrade(player, offer.Level, SkillUpgradeState.Choice.Potency);
            if (GUI.Button(new Rect(panel.xMax - width - 10 * scale, panel.y + 45 * scale, width, 48 * scale), label("BATTLE_UPGRADE_TEMPO_SHORT")))
                sim.ChooseUpgrade(player, offer.Level, SkillUpgradeState.Choice.Tempo);
        }

        private static string ItemName(Func<string, string> label, MatchEconomy.Item item) =>
            label("SHOP_ITEM_" + item.key.ToUpperInvariant());

        private static string Stats(Func<string, string> label, MatchEconomy.Item item)
        {
            var stats = new List<string>(4);
            if (item.hp != 0f) stats.Add(label("SHOP_STAT_HP").Replace("%.0f", item.hp.ToString("0")));
            if (item.attack_damage != 0f) stats.Add(label("SHOP_STAT_ATTACK_DAMAGE").Replace("%.0f", item.attack_damage.ToString("0")));
            if (item.move_speed != 0f) stats.Add(label("SHOP_STAT_MOVE_SPEED").Replace("%.2f", item.move_speed.ToString("0.00")));
            if (item.cooldown_reduction != 0f) stats.Add(label("SHOP_STAT_COOLDOWN_REDUCTION")
                .Replace("%.1f", (100 * item.cooldown_reduction).ToString("0.0")).Replace("%%", "%"));
            return string.Join("  ·  ", stats);
        }
    }
}
