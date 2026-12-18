using System;
using DSPCore;
using HarmonyLib;

namespace StockExchange
{
    /// <summary>
    /// Harmony 补丁集合：
    /// 1) FactorySystem.GameTick 之后结算交易所交易（保留；主驱动在 UiRuntime.UpdateRuntime 里经 DSPCore Lifecycle 每帧调用）；
    /// 2) 解锁通关科技时补上交易所配方；
    /// 3) 拆除交易所时（正常拆除 / 瞬间拆除两条路径）返还缓冲中的物品；
    /// 4) 交易所建筑打开时隐藏原版分馏塔检视窗口（只隐藏根节点，不改任何原版控件），界面改由 DSPCore 通用 UI 的 ExchangeWindow 显示。
    /// </summary>
    internal static class Patches
    {
        /// <summary>由 DSPCore 条件补丁平台装配本程序集的 Harmony 补丁；失败会记录在 DSPCore 诊断中。</summary>
        internal static void Register(Harmony harmony)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }
            global::DSPCore.Patches.Register(
                id: "com.xcm.dsp.stockexchange.gameplay",
                ownerModGuid: Plugin.PluginGuid,
                apply: () => harmony.PatchAll(typeof(Patches).Assembly),
                description: "交易所传送带结算、科技解锁、拆除退款与交易所建筑窗口入口");
        }

        [HarmonyPatch(typeof(FactorySystem), nameof(FactorySystem.GameTick))]
        internal static class FactorySystemGameTickPostfix
        {
            [HarmonyPostfix]
            internal static void Postfix(FactorySystem __instance)
            {
                try
                {
                    ExchangeLogic.TickFactory(__instance);
                }
                catch (Exception e)
                {
                    Plugin.LogError("GameTick postfix failed", e);
                }
            }
        }

        [HarmonyPatch(typeof(GameHistoryData), nameof(GameHistoryData.UnlockTech))]
        internal static class UnlockTechPostfix
        {
            [HarmonyPostfix]
            internal static void Postfix(GameHistoryData __instance, int techId)
            {
                try
                {
                    if (techId == Plugin.UnlockTechId.Value)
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
                    if (!TryGetExchange(__instance, fracId, out _))
                    {
                        return;
                    }
                    ref FractionatorComponent frac = ref __instance.fractionatorPool[fracId];
                    Plugin.LogInfo($"[refund] TakeBackItems_Fractionator path, fracId={fracId}");
                    ExchangeLogic.RefundPending(ref frac, player);
                }
                catch (Exception e)
                {
                    Plugin.LogError("TakeBackItems prefix failed", e);
                }
            }
        }

        // ===== 拆除返还：瞬间拆除 / 沙盒拆除路径（ClearItemsInEntity） =====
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
                    if (__instance.entityPool[entityId].protoId != Plugin.ItemExchange)
                    {
                        return;
                    }
                    var fs = __instance.factorySystem;
                    if (fs == null || fs.fractionatorPool == null)
                    {
                        return;
                    }
                    int fracId = __instance.entityPool[entityId].fractionatorId;
                    if (!TryGetExchange(fs, fracId, out _))
                    {
                        return;
                    }
                    ref FractionatorComponent frac = ref fs.fractionatorPool[fracId];
                    Plugin.LogInfo($"[refund] ClearItemsInEntity path, entityId={entityId} fracId={fracId}");
                    ExchangeLogic.RefundPending(ref frac, GameMain.mainPlayer);
                }
                catch (Exception e)
                {
                    Plugin.LogError("ClearItemsInEntity prefix failed", e);
                }
            }
        }

        // ===== 交易所建筑窗口入口 =====
        // 原版分馏塔界面不再改控件 / 换字 / 重排：UIFractionatorWindow 只负责检视状态机（active / factorySystem / fractionatorId / 关闭清理）。
        // 打开的是本模组交易所时，把原版根节点隐藏即可——ManualBehaviour._Update 在 activeInHierarchy=false 时不会调用
        // UIFractionatorWindow._OnUpdate，原版界面逻辑不会再运行；显示与交互全部交给 DSPCore 通用 UI 的 ExchangeWindow。
        // 真实原版分馏塔（非本模组建筑）完全不触碰。
        [HarmonyPatch(typeof(UIFractionatorWindow), "_OnOpen")]
        internal static class FractionatorWindowOpenPostfix
        {
            [HarmonyPostfix]
            internal static void Postfix(UIFractionatorWindow __instance)
            {
                try
                {
                    if (__instance == null || __instance.fractionatorId <= 0 || __instance.factorySystem == null)
                    {
                        return;
                    }
                    if (!ExchangeLogic.TryGetExchange(__instance.factorySystem, __instance.fractionatorId, out _))
                    {
                        return;
                    }
                    if (__instance.gameObject.activeSelf)
                    {
                        __instance.gameObject.SetActive(false);
                    }
                    ExchangeWindow.OpenForCurrent();
                }
                catch (Exception e)
                {
                    Plugin.LogError("open exchange window failed", e);
                }
            }
        }

        internal static bool TryGetExchange(FactorySystem fs, int fracId, out FractionatorComponent frac)
        {
            return ExchangeLogic.TryGetExchange(fs, fracId, out frac);
        }
    }
}
