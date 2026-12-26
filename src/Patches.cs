using System;
using DSPCore;
using HarmonyLib;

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
    }
}
