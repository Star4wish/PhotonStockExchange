using System;
using DSPCore;
using UnityEngine;

namespace StockExchange
{
    /// <summary>交易所的三种业务模式。</summary>
    internal enum TradeMode
    {
        /// <summary>卖出能量币：侧边进能量币，中间出太阳帆。</summary>
        SellSails = 0,

        /// <summary>买入能量币：侧边进太阳帆，中间出能量币。</summary>
        BuySails = 1,

        /// <summary>兑换临界光子：侧边进能量币，中间出临界光子。</summary>
        BuyPhotons = 2,
    }

    /// <summary>
    /// 交易所运行时逻辑（v0.3.0）：
    /// 全部模拟结算已收口至 Harmony Prefix 拦截的 <see cref="FractionatorComponent.InternalUpdate"/>，
    /// 与原版多线程 `_fractionator_parallel` 及 `P` 键生产统计完全对齐，并彻底跳过原版与 DSPQualitySystem 的分馏逻辑。
    ///
    /// FractionatorComponent 持久化字段映射：
    ///   seed               = 模式 + 1（0 表示旧存档/未初始化，默认 BuySails）
    ///   fluidInputCount    = 输入缓冲数量
    ///   fluidInputInc      = 输入缓冲增产点数（总量，按原版 split_inc 比例守恒）
    ///   productOutputCount = 产出缓冲数量
    ///   fluidOutputInc     = 产出缓冲增产点数（总量，原版 fluidOutputMax=0 时闲置）
    ///   progress           = 千分位累计进度（卖出为毫帆 0..999+，买入为毫币 0..999+）
    ///   fluidOutputCount   = 仅保留兼容极早期 v0.1.0 存档，退款时清空
    /// </summary>
    internal static class ExchangeLogic
    {
        internal const int MaxPendingInput = 20000;
        internal const int MaxOutputBuffer = 200;
        private const int MaxConvertPerTick = 4;

        /// <summary>在 KillEntityFinally 期间抑制跨星瞬移退包（黑雾摧毁）。</summary>
        [ThreadStatic]
        internal static bool SuppressKillRefund;

        internal static int GetMode(in FractionatorComponent frac)
        {
            int v = (int)frac.seed - 1;
            if (v < 0 || v > 2)
            {
                return (int)TradeMode.BuySails;
            }
            return v;
        }

        internal static int ModeInputItem(int mode)
        {
            return mode == (int)TradeMode.BuySails ? Plugin.ItemSunSail : Plugin.RuntimeCoinId;
        }

        internal static int ModeOutputItem(int mode)
        {
            if (mode == (int)TradeMode.BuySails)
            {
                return Plugin.RuntimeCoinId;
            }
            if (mode == (int)TradeMode.SellSails)
            {
                return Plugin.ItemSunSail;
            }
            return Plugin.ItemCriticalPhoton;
        }

        internal static string ModeName(int mode)
        {
            if (mode == (int)TradeMode.SellSails)
            {
                return L10N.T("卖出能量币（币 → 太阳帆）", "Sell coins (coins -> sails)");
            }
            if (mode == (int)TradeMode.BuyPhotons)
            {
                return L10N.T("兑换临界光子（币 → 光子）", "Buy photons (coins -> photons)");
            }
            return L10N.T("买入能量币（太阳帆 → 币）", "Buy coins (sails -> coins)");
        }

        internal static bool TryGetExchange(FactorySystem fs, int fracId, out FractionatorComponent frac)
        {
            frac = default;
            if (fs == null || fs.factory == null || fs.fractionatorPool == null)
            {
                return false;
            }
            if (fracId <= 0 || fracId >= fs.fractionatorPool.Length)
            {
                return false;
            }
            ref FractionatorComponent f = ref fs.fractionatorPool[fracId];
            if (f.id != fracId || f.entityId <= 0)
            {
                return false;
            }
            var entityPool = fs.factory.entityPool;
            if (entityPool == null || f.entityId >= entityPool.Length || entityPool[f.entityId].protoId != Plugin.RuntimeExchangeId)
            {
                return false;
            }
            frac = f;
            return true;
        }

        internal static ExchangeComponent GetOrNullComponent(PlanetFactory factory, int entityId)
        {
            if (Plugin.Mod == null || factory == null || entityId <= 0)
            {
                return null;
            }
            if (factory.TryGetComponent<ExchangeComponent>(entityId, out var comp))
            {
                return comp;
            }
            return null;
        }

        internal static bool IsLimitSatisfied(ExchangeComponent comp, int mode, double price, double tax)
        {
            if (comp == null || !comp.LimitEnabled)
            {
                return true;
            }
            double limit = comp.LimitPriceMilli / 1000.0;
            if (mode == (int)TradeMode.SellSails)
            {
                double yieldSails = price * (1.0 - tax);
                return yieldSails + 1e-6 >= limit;
            }
            if (mode == (int)TradeMode.BuySails)
            {
                double costSails = price * (1.0 + tax);
                return costSails - 1e-6 <= limit;
            }
            return true;
        }

        internal static int ResolveOutputStackSize(ExchangeComponent comp)
        {
            int mode = comp != null ? ExchangeComponent.NormalizeStackMode(comp.OutputStackMode) : 0;
            if (mode == 1 || mode == 2 || mode == 4)
            {
                return mode;
            }
            var history = GameMain.history;
            int piler = history != null ? history.stationPilerLevel : 1;
            if (piler <= 1) return 1;
            if (piler == 2) return 2;
            return 4;
        }

        /// <summary>切换交易所模式；加锁并按玩家背包实际剩余空间安全退款。</summary>
        internal static bool SetMode(FactorySystem fs, int fracId, TradeMode mode, Player player)
        {
            if (!TryGetExchange(fs, fracId, out var current))
            {
                return false;
            }
            int eid = current.entityId;
            if (fs.factory.entityMutexs == null || eid <= 0 || eid >= fs.factory.entityMutexs.Length)
            {
                return false;
            }
            lock (fs.factory.entityMutexs[eid])
            {
                if (!TryGetExchange(fs, fracId, out _))
                {
                    return false;
                }
                ref FractionatorComponent frac = ref fs.fractionatorPool[fracId];
                if (GetMode(in frac) == (int)mode)
                {
                    return true;
                }
                int remaining = RefundPending(ref frac, player, clearRemaining: false);
                if (remaining > 0)
                {
                    // 背包满未能全部退回时拒绝切换模式，杜绝物品混料或丢失
                    Plugin.LogInfo($"[exchange] mode switch blocked: {remaining} buffered items did not fit in inventory");
                    return false;
                }
                frac.seed = (uint)((int)mode + 1);
                frac.progress = 0;
                Plugin.LogInfo($"[exchange] mode -> {mode} (frac {fracId})");
                return true;
            }
        }

        /// <summary>蓝图 / Shift+C/V 粘贴配置到已有实体。</summary>
        internal static void ApplyBlueprintConfig(PlanetFactory factory, int entityId, int[] data)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0 || entityId >= factory.entityPool.Length)
            {
                return;
            }
            if (!ExchangeComponent.IsValidBlueprintData(data))
            {
                return;
            }
            ref EntityData ent = ref factory.entityPool[entityId];
            if (ent.protoId != Plugin.RuntimeExchangeId)
            {
                return;
            }
            var comp = GetOrNullComponent(factory, entityId);
            if (comp != null)
            {
                comp.LimitEnabled = data[1] != 0;
                comp.LimitPriceMilli = ExchangeComponent.ClampLimit(data[2]);
                comp.OutputStackMode = ExchangeComponent.NormalizeStackMode(data[3]);
            }
            var fs = factory.factorySystem;
            int fracId = ent.fractionatorId;
            if (fs != null && fracId > 0 && fs.fractionatorPool != null && fracId < fs.fractionatorPool.Length)
            {
                if (factory.entityMutexs != null && entityId < factory.entityMutexs.Length)
                {
                    lock (factory.entityMutexs[entityId])
                    {
                        ref FractionatorComponent frac = ref fs.fractionatorPool[fracId];
                        if (frac.id == fracId && GetMode(in frac) != data[0])
                        {
                            // 若仓内为空直接切模式；若已有物品则尝试安全退包后再切
                            bool empty = frac.fluidInputCount <= 0 && frac.productOutputCount <= 0 && frac.fluidOutputCount <= 0;
                            if (empty || RefundPending(ref frac, GameMain.mainPlayer, clearRemaining: false) == 0)
                            {
                                frac.seed = (uint)(data[0] + 1);
                                frac.progress = 0;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>手动点击槽位取回缓冲（input=true 取输入槽，false 取产出槽）。绝不删物。</summary>
        internal static int RefundSlot(FactorySystem fs, int fracId, bool isInputSlot, Player player)
        {
            if (player == null || !TryGetExchange(fs, fracId, out var current))
            {
                return 0;
            }
            int eid = current.entityId;
            if (fs.factory.entityMutexs == null || eid <= 0 || eid >= fs.factory.entityMutexs.Length)
            {
                return 0;
            }
            lock (fs.factory.entityMutexs[eid])
            {
                if (!TryGetExchange(fs, fracId, out _))
                {
                    return 0;
                }
                ref FractionatorComponent frac = ref fs.fractionatorPool[fracId];
                int mode = GetMode(in frac);
                if (isInputSlot)
                {
                    int itemId = ModeInputItem(mode);
                    int taken = TryRefundItem(player, itemId, ref frac.fluidInputCount, ref frac.fluidInputInc);
                    return taken;
                }
                else
                {
                    int itemId = ModeOutputItem(mode);
                    int taken = TryRefundItem(player, itemId, ref frac.productOutputCount, ref frac.fluidOutputInc);
                    return taken;
                }
            }
        }

        /// <summary>
        /// 通关科技解锁时把交易所配方补进历史（仅在 OnAfterLoad / OnNewGame / UnlockTech 调用）。
        /// </summary>
        internal static void EnsureRecipeUnlocked()
        {
            if (!Plugin.Registered || DSPGame.IsMenuDemo)
            {
                return;
            }
            var history = GameMain.history;
            if (history == null)
            {
                return;
            }
            int recipeId = Plugin.RuntimeRecipeId;
            int techId = Plugin.UnlockTechId != null ? Plugin.UnlockTechId.Value : 0;
            if (techId <= 0)
            {
                if (!history.RecipeUnlocked(recipeId))
                {
                    history.UnlockRecipe(recipeId);
                }
                return;
            }
            if (!history.RecipeUnlocked(recipeId) && history.TechUnlocked(techId))
            {
                history.UnlockRecipe(recipeId);
            }
        }

        /// <summary>
        /// 由 FractionatorComponent.InternalUpdate Harmony Prefix 调用（S-C1 核心收口）。
        /// 返回 1u 表示工作中，0u 表示待机。
        /// </summary>
        internal static uint ProcessInternalUpdate(
            ref FractionatorComponent frac,
            PlanetFactory factory,
            float power,
            int[] productRegister,
            int[] consumeRegister)
        {
            if (!Plugin.Registered || DSPGame.IsMenuDemo || factory == null)
            {
                frac.isWorking = false;
                return 0u;
            }

            // 彻底抑制原版分馏字段
            frac.fluidInputMax = 0;
            frac.productOutputMax = 0;
            frac.fluidOutputMax = 0;
            frac.fluidId = 0;
            frac.productId = 0;
            frac.fractionSuccess = false;

            var traffic = factory.cargoTraffic;
            var star = factory.planet != null ? factory.planet.star : null;
            if (traffic == null || star == null)
            {
                frac.isWorking = false;
                return 0u;
            }

            int mode = GetMode(in frac);
            if (frac.seed != (uint)(mode + 1))
            {
                frac.seed = (uint)(mode + 1);
            }

            long epoch = PriceService.GetEpoch();
            double price = PriceService.GetPriceAt(star, epoch);
            double tax = Mathf.Clamp((float)Plugin.TaxRate.Value, 0f, 0.5f);

            // 1) 两侧进料（只收当前模式需要的物品，保留增产点数）
            int inputItem = ModeInputItem(mode);
            if (!frac.isOutput1 && frac.belt1 > 0)
            {
                IntakeFromBelt(ref frac, traffic, frac.belt1, inputItem);
            }
            if (!frac.isOutput2 && frac.belt2 > 0)
            {
                IntakeFromBelt(ref frac, traffic, frac.belt2, inputItem);
            }

            bool powered = Plugin.RequirePower == null || !Plugin.RequirePower.Value || power > 0.1f;
            var comp = GetOrNullComponent(factory, frac.entityId);
            bool limitOk = IsLimitSatisfied(comp, mode, price, tax);
            bool didWork = false;

            if (powered)
            {
                if (limitOk)
                {
                    if (mode == (int)TradeMode.BuySails)
                    {
                        didWork |= ConvertBuySails(ref frac, star, epoch, price, tax, productRegister, consumeRegister);
                    }
                    else if (mode == (int)TradeMode.SellSails)
                    {
                        didWork |= ConvertSellSails(ref frac, star, epoch, price, tax, productRegister, consumeRegister);
                    }
                    else
                    {
                        didWork |= ConvertBuyPhotons(ref frac, star, productRegister, consumeRegister);
                    }
                }

                // 2) 中间口出料（即使限价等待，仍继续排空已有产出缓冲）
                int stackSize = ResolveOutputStackSize(comp);
                OutputToBelt(ref frac, traffic, ModeOutputItem(mode), stackSize);
            }

            bool working = powered && (didWork || (limitOk && frac.fluidInputCount > 0) || frac.productOutputCount > 0);
            frac.isWorking = working;
            return working ? 1u : 0u;
        }

        internal static float GetPowerRatio(FactorySystem fs, in FractionatorComponent frac)
        {
            try
            {
                var pf = fs != null ? fs.factory : null;
                var ps = pf != null ? pf.powerSystem : null;
                if (ps == null || frac.pcId <= 0 || frac.pcId >= ps.consumerPool.Length)
                {
                    return 0f;
                }
                int netId = ps.consumerPool[frac.pcId].networkId;
                if (netId <= 0 || ps.netPool == null || netId >= ps.netPool.Length)
                {
                    return 0f;
                }
                var net = ps.netPool[netId];
                return net != null ? (float)net.consumerRatio : 0f;
            }
            catch
            {
                return 0f;
            }
        }

        private static void IntakeFromBelt(ref FractionatorComponent frac, CargoTraffic traffic, int beltId, int itemId)
        {
            if (frac.fluidInputCount >= MaxPendingInput)
            {
                return;
            }
            int got = traffic.GetItemIdAtRear(beltId);
            if (got != itemId)
            {
                return;
            }
            int picked = traffic.TryPickItemAtRear(beltId, itemId, null, out byte stack, out byte inc);
            if (picked > 0 && stack > 0)
            {
                frac.fluidInputCount += stack;
                frac.fluidInputInc += inc;
                frac.fluidInputCargoCount = stack;
            }
        }

        /// <summary>
        /// 买入方向（太阳帆 → 能量币）：对称千分位累计，杜绝小额 Math.Ceiling 100% 暴税。
        /// 每消耗 1 张太阳帆，累计 floor(1000 / (price * (1 + tax))) 毫币，满 1000 产出 1 枚币。
        /// </summary>
        private static bool ConvertBuySails(
            ref FractionatorComponent frac,
            StarData star,
            long epoch,
            double price,
            double tax,
            int[] productRegister,
            int[] consumeRegister)
        {
            double costPerCoin = Math.Max(0.05, price * (1.0 + tax));
            int addMilli = (int)Math.Floor(1000.0 / costPerCoin);
            if (addMilli <= 0)
            {
                addMilli = 1;
            }

            bool worked = false;
            int consumed = 0;
            int guard = 0;
            while (frac.fluidInputCount > 0 && frac.productOutputCount < MaxOutputBuffer && frac.progress < 100000 && guard++ < MaxConvertPerTick)
            {
                int incPart = SplitInc(ref frac.fluidInputCount, ref frac.fluidInputInc, 1);
                frac.progress += addMilli;
                frac.fluidOutputInc += incPart;
                consumed++;
                worked = true;
            }

            int produced = 0;
            while (frac.progress >= 1000 && frac.productOutputCount < MaxOutputBuffer)
            {
                frac.progress -= 1000;
                frac.productOutputCount++;
                frac.productOutputTotal++;
                produced++;
            }

            if (consumed > 0)
            {
                RegisterStat(consumeRegister, Plugin.ItemSunSail, consumed);
            }
            if (produced > 0)
            {
                RegisterStat(productRegister, Plugin.RuntimeCoinId, produced);
                double gross = produced * price;
                double taxSails = gross * tax;
                ExchangeState.RecordBuyCoins(star.index, epoch, produced, gross + taxSails, taxSails);
            }
            return worked;
        }

        /// <summary>
        /// 卖出方向（能量币 → 太阳帆）：每消耗 1 枚币累计 floor(price * (1 - tax) * 1000) 毫帆，满 1000 产出 1 张帆。
        /// </summary>
        private static bool ConvertSellSails(
            ref FractionatorComponent frac,
            StarData star,
            long epoch,
            double price,
            double tax,
            int[] productRegister,
            int[] consumeRegister)
        {
            double sailsPerCoin = Math.Max(0.0, price * (1.0 - tax));
            int addMilli = (int)Math.Floor(sailsPerCoin * 1000.0);
            if (addMilli <= 0 && sailsPerCoin > 0.0)
            {
                addMilli = 1;
            }

            bool worked = false;
            int consumed = 0;
            int guard = 0;
            while (frac.fluidInputCount > 0 && frac.productOutputCount < MaxOutputBuffer && frac.progress < 100000 && guard++ < MaxConvertPerTick)
            {
                int incPart = SplitInc(ref frac.fluidInputCount, ref frac.fluidInputInc, 1);
                frac.progress += addMilli;
                frac.fluidOutputInc += incPart;
                consumed++;
                worked = true;
            }

            int produced = 0;
            while (frac.progress >= 1000 && frac.productOutputCount < MaxOutputBuffer)
            {
                frac.progress -= 1000;
                frac.productOutputCount++;
                frac.productOutputTotal++;
                produced++;
            }

            if (consumed > 0)
            {
                RegisterStat(consumeRegister, Plugin.RuntimeCoinId, consumed);
                double gross = consumed * price;
                double taxSails = gross * tax;
                ExchangeState.RecordSellCoins(star.index, epoch, consumed, gross - taxSails, taxSails);
            }
            if (produced > 0)
            {
                RegisterStat(productRegister, Plugin.ItemSunSail, produced);
            }
            return worked;
        }

        /// <summary>兑换临界光子（能量币 → 光子）：读取 PhotonCoinCost 并支持本星系戴森球折扣。</summary>
        private static bool ConvertBuyPhotons(
            ref FractionatorComponent frac,
            StarData star,
            int[] productRegister,
            int[] consumeRegister)
        {
            int baseCost = Math.Max(1, Plugin.PhotonCoinCost != null ? Plugin.PhotonCoinCost.Value : 10);
            int cost = PriceService.GetEffectivePhotonCost(star, out int discountCoins);
            bool worked = false;
            int produced = 0;
            int consumed = 0;
            int guard = 0;
            while (frac.fluidInputCount >= cost && frac.productOutputCount < MaxOutputBuffer && guard++ < MaxConvertPerTick)
            {
                int incPart = SplitInc(ref frac.fluidInputCount, ref frac.fluidInputInc, cost);
                frac.productOutputCount++;
                frac.productOutputTotal++;
                frac.fluidOutputInc += incPart;
                consumed += cost;
                produced++;
                worked = true;
            }
            if (consumed > 0)
            {
                RegisterStat(consumeRegister, Plugin.RuntimeCoinId, consumed);
            }
            if (produced > 0)
            {
                RegisterStat(productRegister, Plugin.ItemCriticalPhoton, produced);
                ExchangeState.RecordBuyPhotons(produced, consumed, Math.Max(0, baseCost - cost) * produced);
            }
            return worked;
        }

        /// <summary>中间口出料：必须检查 isOutput0，支持 1–4 叠集装输出与增产点数守恒。</summary>
        private static void OutputToBelt(ref FractionatorComponent frac, CargoTraffic traffic, int outputItem, int maxStack)
        {
            int beltId = frac.belt0;
            if (!frac.isOutput0 || beltId <= 0 || frac.productOutputCount <= 0)
            {
                return;
            }
            int stack = Math.Min(maxStack, frac.productOutputCount);
            if (stack <= 0)
            {
                return;
            }
            // 先预览要拆出的增产点数，仅在成功插入传送带后再真实扣减，避免失败丢增产点数。
            int outInc = PeekSplitInc(frac.productOutputCount, frac.fluidOutputInc, stack);
            if (traffic.TryInsertItemAtHead(beltId, outputItem, (byte)stack, (byte)Math.Min(byte.MaxValue, outInc)))
            {
                frac.productOutputCount -= stack;
                frac.fluidOutputInc = Math.Max(0, frac.fluidOutputInc - outInc);
            }
        }

        private static int SplitInc(ref int count, ref int inc, int pick)
        {
            if (count <= 0 || pick <= 0)
            {
                return 0;
            }
            int taken = PeekSplitInc(count, inc, pick);
            count -= pick;
            if (count < 0) count = 0;
            inc -= taken;
            if (inc < 0) inc = 0;
            return taken;
        }

        private static int PeekSplitInc(int totalCount, int totalInc, int pickCount)
        {
            if (totalCount <= 0 || totalInc <= 0 || pickCount <= 0)
            {
                return 0;
            }
            if (pickCount >= totalCount)
            {
                return totalInc;
            }
            int n = totalCount;
            int m = totalInc;
            int baseAvg = m / n;
            int rem = m % n;
            return baseAvg * pickCount + Math.Min(rem, pickCount);
        }

        private static void RegisterStat(int[] register, int itemId, int count)
        {
            if (register != null && itemId > 0 && itemId < register.Length && count > 0)
            {
                register[itemId] += count;
            }
        }

        /// <summary>
        /// 拆除或切换模式时返还缓冲。
        /// 严格按 TryAddItemToPackage 实际返回值扣减；clearRemaining=true 仅用于拆除/黑雾摧毁兜底。
        /// 返回未能退入背包的剩余件数。
        /// </summary>
        internal static int RefundPending(ref FractionatorComponent frac, Player player, bool clearRemaining = false)
        {
            int mode = GetMode(in frac);
            int remaining = 0;

            if (player != null)
            {
                int inputItem = ModeInputItem(mode);
                int outputItem = ModeOutputItem(mode);

                TryRefundItem(player, inputItem, ref frac.fluidInputCount, ref frac.fluidInputInc);
                TryRefundItem(player, outputItem, ref frac.productOutputCount, ref frac.fluidOutputInc);

                // 公平退还已攒满 1 整数单位的千分位进度
                int progressUnits = frac.progress / 1000;
                if (progressUnits > 0 && (mode == (int)TradeMode.SellSails || mode == (int)TradeMode.BuySails))
                {
                    int progItem = mode == (int)TradeMode.SellSails ? Plugin.ItemSunSail : Plugin.RuntimeCoinId;
                    int added = player.TryAddItemToPackage(progItem, progressUnits, 0, false, 0, false);
                    if (added > 0)
                    {
                        frac.progress -= added * 1000;
                    }
                }

                // 兼容极早期旧版本遗留字段（fluidOutputCount 仅用于旧存档太阳帆）
                if (frac.fluidOutputCount > 0)
                {
                    int dummyInc = 0;
                    TryRefundItem(player, Plugin.ItemSunSail, ref frac.fluidOutputCount, ref dummyInc);
                }

                remaining = frac.fluidInputCount + frac.productOutputCount + frac.fluidOutputCount + (frac.progress / 1000);
            }

            if (clearRemaining)
            {
                frac.fluidInputCount = 0;
                frac.fluidInputInc = 0;
                frac.fluidOutputCount = 0;
                frac.fluidOutputInc = 0;
                frac.productOutputCount = 0;
                frac.progress = 0;
                return 0;
            }
            return remaining;
        }

        private static int TryRefundItem(Player player, int itemId, ref int count, ref int inc)
        {
            if (player == null || count <= 0 || itemId <= 0)
            {
                return 0;
            }
            int toSend = count;
            int sendInc = Math.Max(0, inc);
            int added = player.TryAddItemToPackage(itemId, toSend, sendInc, false, 0, false);
            if (added <= 0)
            {
                return 0;
            }
            if (added >= count)
            {
                int ret = count;
                count = 0;
                inc = 0;
                return ret;
            }
            // 按比例扣减剩余增产点数
            int incTaken = PeekSplitInc(count, inc, added);
            count -= added;
            inc = Math.Max(0, inc - incTaken);
            return added;
        }
    }

    /// <summary>确定性星系价格 + 可选星系供需滑点 + 戴森球光子折扣。</summary>
    public static class PriceService
    {
        public static long GetEpoch()
        {
            double tps = GameMain.tickPerSec > 0.0 ? GameMain.tickPerSec : 60.0;
            int minutes = Math.Max(1, Plugin.PricePeriodMinutes != null ? Plugin.PricePeriodMinutes.Value : 10);
            long period = (long)(tps * 60.0 * minutes);
            return period <= 0 ? 0 : GameMain.gameTick / period;
        }

        public static double GetSecondsUntilNextEpoch()
        {
            double tps = GameMain.tickPerSec > 0.0 ? GameMain.tickPerSec : 60.0;
            int minutes = Math.Max(1, Plugin.PricePeriodMinutes != null ? Plugin.PricePeriodMinutes.Value : 10);
            long period = (long)(tps * 60.0 * minutes);
            if (period <= 0)
            {
                return 0.0;
            }
            long rem = period - (GameMain.gameTick % period);
            return rem / tps;
        }

        public static double GetPrice(StarData star)
        {
            return GetPriceAt(star, GetEpoch());
        }

        public static double GetPriceAt(StarData star, long epoch)
        {
            double p = GetBasePriceAtContinuous(star, epoch);
            if (star != null)
            {
                double impact = ExchangeState.GetImpactOffset(star.index, GetEpoch());
                p = ClampPrice(p * (1.0 + impact));
            }
            return p;
        }

        /// <summary>连续版本（用于 K 线在一个周期内采样开/高/低/收）。</summary>
        public static double GetPriceAtContinuous(StarData star, double epoch)
        {
            double p = GetBasePriceAtContinuous(star, epoch);
            if (star != null && Math.Abs(epoch - GetEpoch()) <= 1.0)
            {
                double impact = ExchangeState.GetImpactOffset(star.index, GetEpoch());
                p = ClampPrice(p * (1.0 + impact));
            }
            return p;
        }

        private static double GetBasePriceAtContinuous(StarData star, double epoch)
        {
            if (star == null)
            {
                return Math.Max(0.2, Plugin.BasePrice != null ? Plugin.BasePrice.Value : 1.0);
            }
            double basePrice = Plugin.BasePrice != null ? Plugin.BasePrice.Value : 1.0;
            double spread = Plugin.RegionSpread != null ? Plugin.RegionSpread.Value : 0.3;
            double vol = Plugin.Volatility != null ? Plugin.Volatility.Value : 0.15;

            double regionUnit = Hash01(star.seed, star.index * 31 + 7);
            double region = 1.0 + spread * (regionUnit * 2.0 - 1.0);

            double phase = Hash01(star.seed * 17 + 3, star.index * 131 + 11) * Math.PI * 2.0;
            double wave = 0.65 * Math.Sin(epoch * 0.90 + phase) +
                          0.35 * Math.Sin(epoch * 0.37 + phase * 2.1);

            return ClampPrice(basePrice * region * (1.0 + vol * wave));
        }

        private static double ClampPrice(double p)
        {
            if (p < 0.2) return 0.2;
            if (p > 5.0) return 5.0;
            return p;
        }

        /// <summary>税后双精度对称报价：买入（帆→币）每币成本，卖出（币→帆）每币收益。</summary>
        public static void GetQuotes(double price, out double buyCostSails, out double sellYieldSails)
        {
            double tax = Math.Max(0.0, Math.Min(0.5, Plugin.TaxRate != null ? Plugin.TaxRate.Value : 0.02));
            buyCostSails = Math.Max(0.05, price * (1.0 + tax));
            sellYieldSails = Math.Max(0.0, price * (1.0 - tax));
        }

        /// <summary>计算本星系实际临界光子兑换单价（支持戴森球发电量折扣，最高减免 30%）。</summary>
        public static int GetEffectivePhotonCost(StarData star, out int discountPct)
        {
            discountPct = 0;
            int baseCost = Math.Max(1, Plugin.PhotonCoinCost != null ? Plugin.PhotonCoinCost.Value : 10);
            if (star == null || Plugin.EnableDysonPhotonDiscount == null || !Plugin.EnableDysonPhotonDiscount.Value)
            {
                return baseCost;
            }
            try
            {
                var data = GameMain.data;
                if (data == null || data.dysonSpheres == null || star.index < 0 || star.index >= data.dysonSpheres.Length)
                {
                    return baseCost;
                }
                var sphere = data.dysonSpheres[star.index];
                if (sphere == null || sphere.energyGenCurrentTick <= 0)
                {
                    return baseCost;
                }
                // 功率换算：energyGenCurrentTick * 60 = 瓦特。1 GW 约减 10%，10 GW 封顶 30%。
                double gw = (sphere.energyGenCurrentTick * 60.0) / 1e9;
                double ratio = Math.Min(0.30, Math.Log10(1.0 + gw) * 0.25);
                if (ratio <= 0.01)
                {
                    return baseCost;
                }
                discountPct = (int)Math.Round(ratio * 100.0);
                return Math.Max(1, (int)Math.Round(baseCost * (1.0 - ratio)));
            }
            catch
            {
                return baseCost;
            }
        }

        private static double Hash01(int a, int b)
        {
            unchecked
            {
                ulong h = 1469598103934665603UL;
                h = (h ^ (uint)a) * 1099511628211UL;
                h = (h ^ (uint)b) * 1099511628211UL;
                h = (h ^ (h >> 33)) * 0xff51afd7ed558ccdUL;
                h = (h ^ (h >> 33)) * 0xc4ceb9fe1a85ec53UL;
                h ^= h >> 33;
                return (h % 1000000UL) / 1000000.0;
            }
        }
    }
}
