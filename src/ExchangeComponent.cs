using System;
using System.IO;
using DSPCore;

namespace StockExchange
{
    /// <summary>
    /// 挂在每座「光子证券交易所」实体上的 DSPCore 0.3.0 扩展组件。
    /// 天然随 .dspcore 持久化、自动跟随实体拆除/升级清理，并与 Shift+C/V 蓝图复制互通。
    /// </summary>
    public sealed class ExchangeComponent : CoreFactoryComponent
    {
        public const int ComponentVersion = 1;
        public const int DefaultLimitPriceMilli = 1000; // 1.000 帆/币

        /// <summary>是否启用限价单条件。</summary>
        public bool LimitEnabled { get; set; }

        /// <summary>限价阈值（千分位：1200 表示 1.200 帆/币）。</summary>
        public int LimitPriceMilli { get; set; } = DefaultLimitPriceMilli;

        /// <summary>出口集装模式：0=自动跟随科技上限（1..4 叠），1/2/4=固定叠数。</summary>
        public int OutputStackMode { get; set; }

        public int[] ToBlueprintData(int tradeMode)
        {
            return new[]
            {
                tradeMode,
                LimitEnabled ? 1 : 0,
                LimitPriceMilli,
                OutputStackMode,
            };
        }

        public static bool IsValidBlueprintData(int[] data)
        {
            if (data == null || data.Length != 4)
            {
                return false;
            }
            int mode = data[0];
            int stack = data[3];
            return mode >= 0 && mode <= 2 &&
                   (data[1] == 0 || data[1] == 1) &&
                   data[2] >= 50 && data[2] <= 20000 &&
                   (stack == 0 || stack == 1 || stack == 2 || stack == 4);
        }

        public override void Export(BinaryWriter writer)
        {
            writer.Write(ComponentVersion);
            writer.Write(LimitEnabled);
            writer.Write(LimitPriceMilli);
            writer.Write(OutputStackMode);
        }

        public override void Import(BinaryReader reader)
        {
            int ver = reader.ReadInt32();
            if (ver == 1)
            {
                LimitEnabled = reader.ReadBoolean();
                LimitPriceMilli = ClampLimit(reader.ReadInt32());
                OutputStackMode = NormalizeStackMode(reader.ReadInt32());
            }
        }

        public static int ClampLimit(int milli)
        {
            if (milli < 50) return 50;
            if (milli > 20000) return 20000;
            return milli;
        }

        public static int NormalizeStackMode(int mode)
        {
            if (mode == 1 || mode == 2 || mode == 4) return mode;
            return 0;
        }
    }

    /// <summary>
    /// 可选接入 DSPCore 生产过程注册表，供外部量化计算器 MOD 读取单机稳态参考。
    /// </summary>
    internal sealed class ExchangeProductionProvider : IProductionProcessProvider
    {
        public System.Collections.Generic.IEnumerable<IProductionProcess> GetProcesses()
        {
            yield return new ExchangeProcess(
                "sell-coin",
                StockExchangeLocalization.ProdSellName,
                Plugin.RuntimeCoinId,
                Plugin.ItemSunSail,
                1,
                1);
            yield return new ExchangeProcess(
                "buy-coin",
                StockExchangeLocalization.ProdBuyName,
                Plugin.ItemSunSail,
                Plugin.RuntimeCoinId,
                1,
                1);
            yield return new ExchangeProcess(
                "buy-photon",
                StockExchangeLocalization.ProdPhotonName,
                Plugin.RuntimeCoinId,
                Plugin.ItemCriticalPhoton,
                Math.Max(1, Plugin.PhotonCoinCost != null ? Plugin.PhotonCoinCost.Value : 10),
                1);
        }

        private sealed class ExchangeProcess : ModProductionProcess, IProductionProcess
        {
            private readonly string _id;
            private readonly string _nameKey;
            private readonly int _inputId;
            private readonly int _outputId;
            private readonly int _inputCount;
            private readonly int _outputCount;

            public ExchangeProcess(string id, string nameKey, int inputId, int outputId, int inputCount, int outputCount)
                : base(Plugin.Mod)
            {
                _id = id;
                _nameKey = nameKey;
                _inputId = inputId;
                _outputId = outputId;
                _inputCount = inputCount;
                _outputCount = outputCount;
            }

            public string ProcessId => _id;
            public string Category => "Exchange";
            public string DisplayNameKey => _nameKey;
            public string IconPath => "Icons/ItemRecipe/fractionator";
            public System.Collections.Generic.IReadOnlyList<int> MachineItemIds => new[] { Plugin.RuntimeExchangeId };
            public ProductionMechanisms Mechanisms => ProductionMechanisms.BeltThroughput | ProductionMechanisms.UsesStandardProliferator;
            public System.Collections.Generic.IReadOnlyList<ProductionParameterSpec> Parameters => Array.Empty<ProductionParameterSpec>();

            public ProductionRateResult Evaluate(int machineItemId, in ProductionEvalContext context)
            {
                double opsPerMin = 4.0 * 60.0 * 60.0 / Math.Max(1, _inputCount);
                return new ProductionRateResult(
                    new[] { new ItemRate(_inputId, opsPerMin * _inputCount) },
                    new[] { new ItemRate(_outputId, opsPerMin * _outputCount) },
                    720000.0,
                    36000.0);
            }
        }
    }
}
