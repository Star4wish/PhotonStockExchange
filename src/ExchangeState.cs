using System;
using System.Collections.Generic;
using System.IO;
using DSPCore;

namespace StockExchange
{
    /// <summary>
    /// 存档级状态（供需滑点偏移量 + 累计盈亏账本）与跨档 UI 偏好。
    /// 所有可变状态均为线程安全（兼容 _fractionator_parallel 工作线程并发结算），
    /// 并在新档 / 读档前 / load(null) 时全量重置。
    /// </summary>
    internal static class ExchangeState
    {
        private const int SaveVersion = 1;
        private const int GlobalPrefsVersion = 1;
        private const double DecayPerEpoch = 0.70; // 每期保留 70%（向基准价衰减 30%）
        private const double ImpactScale = 0.00015; // 每 1000 币净买压约推高 +15%
        private const double MaxImpactAbs = 0.45;   // 供需滑点上限 ±45%

        private static readonly object Sync = new object();

        // ===== 存档级：星系净买压偏移 =====
        private static readonly Dictionary<int, double> StarPressure = new Dictionary<int, double>();
        private static long _lastDecayEpoch = long.MinValue;
        private static int _impactRevision;

        // ===== 存档级：累计盈亏账本 =====
        private static long _totalCoinsBought;
        private static long _totalCoinsSold;
        private static long _totalPhotonsBought;
        private static long _totalSailsSpentBuying;
        private static long _totalSailsEarnedSelling;
        private static long _totalTaxSails;
        private static long _totalDysonDiscountCoins;
        private static int _ledgerRevision;

        // ===== 跨档 UI 偏好（Mod.GlobalData） =====
        internal static int PrefSortMode;          // 0=便宜优先, 1=贵优先, 2=距离近优先
        internal static bool PrefOnlyDeployed;
        internal static int PrefPinnedStarIndex = -1;
        internal static int PrefPinnedStarSeed;
        internal static int PrefPinnedGalaxySeed;

        internal struct LedgerSnapshot
        {
            public long CoinsBought;
            public long CoinsSold;
            public long PhotonsBought;
            public long SailsSpentBuying;
            public long SailsEarnedSelling;
            public long TaxSails;
            public long DysonDiscountCoins;
            public long NetProfitSails => SailsEarnedSelling - SailsSpentBuying;
            public int Revision;
        }

        internal static int ImpactRevision
        {
            get
            {
                lock (Sync)
                {
                    return _impactRevision;
                }
            }
        }

        internal static void ResetAll()
        {
            lock (Sync)
            {
                StarPressure.Clear();
                _lastDecayEpoch = long.MinValue;
                _impactRevision++;
                _totalCoinsBought = 0;
                _totalCoinsSold = 0;
                _totalPhotonsBought = 0;
                _totalSailsSpentBuying = 0;
                _totalSailsEarnedSelling = 0;
                _totalTaxSails = 0;
                _totalDysonDiscountCoins = 0;
                _ledgerRevision++;
            }
        }

        internal static void RegisterSaveAndPrefs(ModContext mod)
        {
            DspCoreCompat.RegisterSave(mod, LoadSaveData, WriteSaveData);
            DspCoreCompat.RegisterGlobalData(mod, LoadGlobalPrefs, WriteGlobalPrefs);
        }

        internal static void SaveGlobalPrefs()
        {
            try
            {
                if (Plugin.Mod != null)
                {
                    DspCoreCompat.SaveGlobalData(Plugin.Mod, WriteGlobalPrefs);
                }
            }
            catch (Exception e)
            {
                Plugin.LogError("save global prefs failed", e);
            }
        }

        private static void WriteGlobalPrefs(BinaryWriter writer)
        {
            writer.Write(GlobalPrefsVersion);
            writer.Write(PrefSortMode);
            writer.Write(PrefOnlyDeployed);
            writer.Write(PrefPinnedStarIndex);
            writer.Write(PrefPinnedStarSeed);
            writer.Write(PrefPinnedGalaxySeed);
        }

        private static void LoadGlobalPrefs(BinaryReader reader)
        {
            try
            {
                if (reader == null)
                {
                    return;
                }
                int ver = reader.ReadInt32();
                if (ver != GlobalPrefsVersion)
                {
                    return;
                }
                PrefSortMode = Math.Max(0, Math.Min(2, reader.ReadInt32()));
                PrefOnlyDeployed = reader.ReadBoolean();
                PrefPinnedStarIndex = reader.ReadInt32();
                PrefPinnedStarSeed = reader.ReadInt32();
                PrefPinnedGalaxySeed = reader.ReadInt32();
            }
            catch (Exception e)
            {
                Plugin.LogError("load global prefs failed", e);
            }
        }

        private static void LoadSaveData(BinaryReader reader)
        {
            // 新档或缺失块时 reader == null，务必在此全量复位静态状态。
            ResetAll();
            if (reader == null)
            {
                return;
            }
            int ver = reader.ReadInt32();
            if (ver != SaveVersion)
            {
                throw new SaveImportRejectedException($"Unsupported PhotonStockExchange save version: {ver}");
            }
            lock (Sync)
            {
                _lastDecayEpoch = reader.ReadInt64();
                int count = reader.ReadInt32();
                if (count < 0 || count > 4096)
                {
                    throw new SaveImportRejectedException($"Invalid star pressure count: {count}");
                }
                for (int i = 0; i < count; i++)
                {
                    int starIdx = reader.ReadInt32();
                    double pressure = reader.ReadDouble();
                    if (!double.IsNaN(pressure) && !double.IsInfinity(pressure))
                    {
                        StarPressure[starIdx] = ClampPressure(pressure);
                    }
                }
                _totalCoinsBought = reader.ReadInt64();
                _totalCoinsSold = reader.ReadInt64();
                _totalPhotonsBought = reader.ReadInt64();
                _totalSailsSpentBuying = reader.ReadInt64();
                _totalSailsEarnedSelling = reader.ReadInt64();
                _totalTaxSails = reader.ReadInt64();
                _totalDysonDiscountCoins = reader.ReadInt64();
                _impactRevision++;
                _ledgerRevision++;
            }
        }

        private static void WriteSaveData(BinaryWriter writer)
        {
            lock (Sync)
            {
                writer.Write(SaveVersion);
                writer.Write(_lastDecayEpoch);
                writer.Write(StarPressure.Count);
                foreach (var kv in StarPressure)
                {
                    writer.Write(kv.Key);
                    writer.Write(kv.Value);
                }
                writer.Write(_totalCoinsBought);
                writer.Write(_totalCoinsSold);
                writer.Write(_totalPhotonsBought);
                writer.Write(_totalSailsSpentBuying);
                writer.Write(_totalSailsEarnedSelling);
                writer.Write(_totalTaxSails);
                writer.Write(_totalDysonDiscountCoins);
            }
        }

        private static void EnsureDecayedLocked(long currentEpoch)
        {
            if (_lastDecayEpoch == long.MinValue)
            {
                _lastDecayEpoch = currentEpoch;
                return;
            }
            if (currentEpoch <= _lastDecayEpoch)
            {
                return;
            }
            long steps = Math.Min(64, currentEpoch - _lastDecayEpoch);
            double factor = Math.Pow(DecayPerEpoch, steps);
            _lastDecayEpoch = currentEpoch;
            if (StarPressure.Count == 0)
            {
                return;
            }
            List<int> toRemove = null;
            List<KeyValuePair<int, double>> updates = null;
            foreach (var kv in StarPressure)
            {
                double next = kv.Value * factor;
                if (Math.Abs(next) < 1e-4)
                {
                    (toRemove ??= new List<int>()).Add(kv.Key);
                }
                else
                {
                    (updates ??= new List<KeyValuePair<int, double>>()).Add(new KeyValuePair<int, double>(kv.Key, next));
                }
            }
            if (updates != null)
            {
                for (int i = 0; i < updates.Count; i++)
                {
                    StarPressure[updates[i].Key] = updates[i].Value;
                }
            }
            if (toRemove != null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                {
                    StarPressure.Remove(toRemove[i]);
                }
            }
            _impactRevision++;
        }

        /// <summary>读取某星系当前的供需滑点乘数偏移（0.0 表示无偏移，+0.05 表示 +5%）。</summary>
        internal static double GetImpactOffset(int starIndex, long currentEpoch)
        {
            if (Plugin.EnableMarketImpact == null || !Plugin.EnableMarketImpact.Value)
            {
                return 0.0;
            }
            lock (Sync)
            {
                EnsureDecayedLocked(currentEpoch);
                if (StarPressure.TryGetValue(starIndex, out double pressure))
                {
                    return pressure;
                }
                return 0.0;
            }
        }

        /// <summary>记录一次买币（推高价格，deltaCoins &gt; 0）或卖币（压低价格，deltaCoins &lt; 0）。</summary>
        internal static void RecordBuyCoins(int starIndex, long currentEpoch, int coins, double sailsSpent, double taxSails)
        {
            lock (Sync)
            {
                if (Plugin.EnableMarketImpact != null && Plugin.EnableMarketImpact.Value && coins > 0)
                {
                    EnsureDecayedLocked(currentEpoch);
                    StarPressure.TryGetValue(starIndex, out double cur);
                    StarPressure[starIndex] = ClampPressure(cur + coins * ImpactScale);
                    _impactRevision++;
                }
                _totalCoinsBought += coins;
                _totalSailsSpentBuying += (long)Math.Round(sailsSpent);
                _totalTaxSails += (long)Math.Round(taxSails);
                _ledgerRevision++;
            }
        }

        internal static void RecordSellCoins(int starIndex, long currentEpoch, int coins, double sailsEarned, double taxSails)
        {
            lock (Sync)
            {
                if (Plugin.EnableMarketImpact != null && Plugin.EnableMarketImpact.Value && coins > 0)
                {
                    EnsureDecayedLocked(currentEpoch);
                    StarPressure.TryGetValue(starIndex, out double cur);
                    StarPressure[starIndex] = ClampPressure(cur - coins * ImpactScale);
                    _impactRevision++;
                }
                _totalCoinsSold += coins;
                _totalSailsEarnedSelling += (long)Math.Round(sailsEarned);
                _totalTaxSails += (long)Math.Round(taxSails);
                _ledgerRevision++;
            }
        }

        internal static void RecordBuyPhotons(int photons, int coinsSpent, int discountCoinsSaved)
        {
            lock (Sync)
            {
                _totalPhotonsBought += photons;
                _totalCoinsSold += coinsSpent;
                _totalDysonDiscountCoins += Math.Max(0, discountCoinsSaved);
                _ledgerRevision++;
            }
        }

        internal static LedgerSnapshot GetLedger()
        {
            lock (Sync)
            {
                return new LedgerSnapshot
                {
                    CoinsBought = _totalCoinsBought,
                    CoinsSold = _totalCoinsSold,
                    PhotonsBought = _totalPhotonsBought,
                    SailsSpentBuying = _totalSailsSpentBuying,
                    SailsEarnedSelling = _totalSailsEarnedSelling,
                    TaxSails = _totalTaxSails,
                    DysonDiscountCoins = _totalDysonDiscountCoins,
                    Revision = _ledgerRevision,
                };
            }
        }

        private static double ClampPressure(double v)
        {
            if (v > MaxImpactAbs) return MaxImpactAbs;
            if (v < -MaxImpactAbs) return -MaxImpactAbs;
            return v;
        }
    }
}
