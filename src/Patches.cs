using System;
using System.Collections.Generic;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace StockExchange
{
    /// <summary>
    /// Harmony 补丁集合（v0.3.0）：
    /// 1) 拦截 FractionatorComponent.InternalUpdate（Priority.High）：彻底跳过原版分馏与 DSPQualitySystem 逻辑，修复幽灵物品 item=0 缺陷（S-C1）；
    /// 2) 解锁科技时补上交易所配方；
    /// 3) 正常拆除与沙盒拆除安全退款（S-H3），区分黑雾摧毁（KillEntityFinally）不跨星瞬移退包；
    /// 4) 建筑检视窗口已迁移至 DSPCore 0.3.0 Mod.BindBuildingWindow（S-H1），不再需要 UIFractionatorWindow 补丁。
    /// </summary>
    internal static class Patches
    {
        internal static void Register(ModContext mod, Harmony harmony)
        {
            if (mod == null) throw new ArgumentNullException(nameof(mod));
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));

            mod.Patch(
                id: "com.xcm.dsp.stockexchange.gameplay",
                apply: () => harmony.PatchAll(typeof(Patches).Assembly),
                p => p.Description = "交易所 InternalUpdate 独占结算、科技解锁与安全拆除退款");
        }

        // ===== S-C1：独占拦截 FractionatorComponent.InternalUpdate（高优先级跳过原版与 DSPQualitySystem） =====
        [HarmonyPatch(typeof(FractionatorComponent), nameof(FractionatorComponent.InternalUpdate))]
        internal static class FractionatorInternalUpdatePrefix
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.High)]
            internal static bool Prefix(
                ref FractionatorComponent __instance,
                PlanetFactory factory,
                float power,
                int[] productRegister,
                int[] consumeRegister,
                ref uint __result)
            {
                try
                {
                    if (factory == null || factory.entityPool == null)
                    {
                        return true;
                    }
                    int eid = __instance.entityId;
                    if (eid <= 0 || eid >= factory.entityPool.Length)
                    {
                        return true;
                    }
                    if (factory.entityPool[eid].protoId != Plugin.RuntimeExchangeId)
                    {
                        return true;
                    }
                    __result = ExchangeLogic.ProcessInternalUpdate(
                        ref __instance, factory, power, productRegister, consumeRegister);
                    return false;
                }
                catch (Exception e)
                {
                    Plugin.LogError("InternalUpdate prefix failed", e);
                    __result = 0u;
                    return false;
                }
            }
        }

        [HarmonyPatch(typeof(GameHistoryData), nameof(GameHistoryData.UnlockTech))]
        internal static class UnlockTechPostfix
        {
            [HarmonyPostfix]
            internal static void Postfix(int techId)
            {
                try
                {
                    if (Plugin.UnlockTechId != null && techId == Plugin.UnlockTechId.Value)
                    {
                        ExchangeLogic.EnsureRecipeUnlocked();
                    }
                }
                catch (Exception e)
                {
                    Plugin.LogError("UnlockTech postfix failed", e);
                }
            }
        }

        // ===== 拆除返还：正常拆除路径 =====
        [HarmonyPatch(typeof(FactorySystem), nameof(FactorySystem.TakeBackItems_Fractionator))]
        internal static class TakeBackItemsFractionatorPrefix
        {
            [HarmonyPrefix]
            internal static void Prefix(FactorySystem __instance, Player player, int fracId)
            {
                try
                {
                    if (!ExchangeLogic.TryGetExchange(__instance, fracId, out _))
                    {
                        return;
                    }
                    ref FractionatorComponent frac = ref __instance.fractionatorPool[fracId];
                    Plugin.LogInfo($"[refund] TakeBackItems_Fractionator path, fracId={fracId}");
                    // 正常拆除：按实际返回值退款；背包满未能放入的余量清零避免残留在池中被下一台复用
                    ExchangeLogic.RefundPending(ref frac, player, clearRemaining: true);
                }
                catch (Exception e)
                {
                    Plugin.LogError("TakeBackItems prefix failed", e);
                }
            }
        }

        // ===== 黑雾摧毁隔离：KillEntityFinally 期间抑制跨星瞬移退包 =====
        [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.KillEntityFinally))]
        internal static class KillEntityFinallyPatch
        {
            [HarmonyPrefix]
            internal static void Prefix(out bool __state)
            {
                __state = ExchangeLogic.SuppressKillRefund;
                ExchangeLogic.SuppressKillRefund = true;
            }

            [HarmonyFinalizer]
            internal static Exception Finalizer(Exception __exception, bool __state)
            {
                ExchangeLogic.SuppressKillRefund = __state;
                return __exception;
            }
        }

        // ===== 沙盒 / 瞬间拆除路径（ClearItemsInEntity） =====
        [HarmonyPatch(typeof(PlanetFactory), nameof(PlanetFactory.ClearItemsInEntity))]
        internal static class ClearItemsInEntityPrefix
        {
            [HarmonyPrefix]
            internal static void Prefix(PlanetFactory __instance, int entityId)
            {
                try
                {
                    if (__instance == null || __instance.entityPool == null ||
                        entityId <= 0 || entityId >= __instance.entityPool.Length)
                    {
                        return;
                    }
                    if (__instance.entityPool[entityId].protoId != Plugin.RuntimeExchangeId)
                    {
                        return;
                    }
                    var fs = __instance.factorySystem;
                    if (fs == null || fs.fractionatorPool == null)
                    {
                        return;
                    }
                    int fracId = __instance.entityPool[entityId].fractionatorId;
                    if (!ExchangeLogic.TryGetExchange(fs, fracId, out _))
                    {
                        return;
                    }
                    ref FractionatorComponent frac = ref fs.fractionatorPool[fracId];
                    if (ExchangeLogic.SuppressKillRefund)
                    {
                        Plugin.LogInfo($"[refund] ClearItemsInEntity suppressed (DarkFog/kill), entityId={entityId}");
                        ExchangeLogic.RefundPending(ref frac, player: null, clearRemaining: true);
                    }
                    else
                    {
                        Plugin.LogInfo($"[refund] ClearItemsInEntity path, entityId={entityId} fracId={fracId}");
                        ExchangeLogic.RefundPending(ref frac, GameMain.mainPlayer, clearRemaining: true);
                    }
                }
                catch (Exception e)
                {
                    Plugin.LogError("ClearItemsInEntity prefix failed", e);
                }
            }
        }

        // ===== 原版选择器内的 DSPCore 全局页签：隐藏「星际行情」并按锚点对公式重排同组自定义页签 =====
        /// <summary>
        /// DSPCore TabRuntime 会把全局页签投射进原版选择器。本类隐藏本模组的「星际行情」页签
        /// （名称 dspcore-tab-market），并按与 DSPCore.TabRuntime.BuildBindings 相同的无状态
        /// 锚点对公式重排同父节点下剩余的 dspcore-tab-* 页签，重复调用幂等。
        /// </summary>
        internal static class DspCoreTabCompactor
        {
            private const string TabPrefix = "dspcore-tab-";
            private const string MarketTabName = "dspcore-tab-market";

            internal static void Apply(Component root)
            {
                if (root == null) return;

                UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true) ?? Array.Empty<UIButton>();
                for (int i = 0; i < buttons.Length; i++)
                {
                    UIButton button = buttons[i];
                    if (button == null) continue;
                    if (button.gameObject.name == MarketTabName && button.gameObject.activeSelf)
                    {
                        button.gameObject.SetActive(false);
                    }
                }

                if (!TryGetAnchorPair(root, out RectTransform anchor1, out RectTransform anchor2, out Vector2 fallbackStep)) return;

                Vector2 step = anchor1 != null
                    ? anchor2.anchoredPosition - anchor1.anchoredPosition
                    : fallbackStep;
                if (step.sqrMagnitude < 1f) step = fallbackStep;

                var active = new List<UIButton>();
                for (int i = 0; i < buttons.Length; i++)
                {
                    UIButton b = buttons[i];
                    if (b == null) continue;
                    if (!b.gameObject.activeSelf) continue;
                    if (!b.gameObject.name.StartsWith(TabPrefix, StringComparison.Ordinal)) continue;
                    if (b.transform.parent != anchor2.parent) continue;
                    if (!(b.transform is RectTransform)) continue;
                    active.Add(b);
                }

                active.Sort((a, b) =>
                {
                    int cmp = a.data.CompareTo(b.data);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.gameObject.name, b.gameObject.name);
                });

                for (int k = 0; k < active.Count; k++)
                {
                    RectTransform rect = (RectTransform)active[k].transform;
                    rect.anchorMin = anchor2.anchorMin;
                    rect.anchorMax = anchor2.anchorMax;
                    rect.pivot = anchor2.pivot;
                    rect.anchoredPosition = anchor2.anchoredPosition + step * (k + 1);
                }
            }

            private static bool TryGetAnchorPair(Component root, out RectTransform anchor1, out RectTransform anchor2, out Vector2 fallbackStep)
            {
                anchor1 = null;
                anchor2 = null;
                fallbackStep = new Vector2(70f, 0f);

                UIButton first = null;
                UIButton second = null;

                if (root is UIReplicatorWindow replicator)
                {
                    first = replicator.typeButton1;
                    second = replicator.typeButton2;
                }
                else if (root is UIRecipePicker recipePicker)
                {
                    first = recipePicker.typeButton1;
                    second = recipePicker.typeButton2;
                }
                else if (root is UIItemPicker itemPicker)
                {
                    first = itemPicker.typeButton1;
                    second = itemPicker.typeButton2;
                }
                else if (root is UILootFilter lootFilter)
                {
                    first = lootFilter.typeButton2;
                    second = lootFilter.typeButton3;
                }
                else if (root is UISignalPicker signalPicker)
                {
                    first = signalPicker.typeButton7 ?? signalPicker.typeButton1;
                    second = signalPicker.typeButton8 ?? signalPicker.typeButton2;
                }
                else
                {
                    return false;
                }

                anchor1 = first != null ? first.transform as RectTransform : null;
                anchor2 = second != null ? second.transform as RectTransform : null;
                return anchor2 != null;
            }
        }

        /// <summary>
        /// 仅做表面过滤：隐藏「星际行情」并压缩同组页签。
        /// 不补丁 UIItemPicker——物品筛选器保留「证券交易所」页签，便于筛选 6008/6009。
        /// </summary>
        [HarmonyPatch]
        internal static class DspCoreTabSurfacePatches
        {
            private const string DspCoreHarmonyId = "org.dspmodding.dspcore";

            private static void Apply(Component window)
            {
                try
                {
                    DspCoreTabCompactor.Apply(window);
                }
                catch (Exception e)
                {
                    Plugin.LogError("dspcore tab compact failed", e);
                }
            }

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIReplicatorWindow), "_OnCreate")]
            private static void ReplicatorWindowCreated(UIReplicatorWindow __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIReplicatorWindow), "_OnOpen")]
            private static void ReplicatorWindowOpened(UIReplicatorWindow __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIReplicatorWindow), "OnTypeButtonClick")]
            private static void ReplicatorWindowClicked(UIReplicatorWindow __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIRecipePicker), "_OnCreate")]
            private static void RecipePickerCreated(UIRecipePicker __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIRecipePicker), "_OnOpen")]
            private static void RecipePickerOpened(UIRecipePicker __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UIRecipePicker), "OnTypeButtonClick")]
            private static void RecipePickerClicked(UIRecipePicker __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UISignalPicker), "_OnCreate")]
            private static void SignalPickerCreated(UISignalPicker __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UISignalTagPicker), "_OnCreate")]
            private static void SignalTagPickerCreated(UISignalTagPicker __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UILootFilter), "_OnCreate")]
            private static void LootFilterCreated(UILootFilter __instance) => Apply(__instance);

            [HarmonyPostfix]
            [HarmonyAfter(DspCoreHarmonyId)]
            [HarmonyPatch(typeof(UILootFilter), "OnTypeButtonClick")]
            private static void LootFilterClicked(UILootFilter __instance) => Apply(__instance);
        }
    }
}
