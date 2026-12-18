using DSPCore;

namespace StockExchange
{
    /// <summary>
    /// DSPCore-owned authoring text. Prototypes and key bindings carry stable keys only;
    /// DSPCore resolves these entries when it populates the game's localization tables.
    /// </summary>
    internal static class StockExchangeLocalization
    {
        internal const string TitleKey = "stockexchange.title";
        internal const string CoinNameKey = "stockexchange.item.energy-coin.name";
        internal const string CoinDescriptionKey = "stockexchange.item.energy-coin.description";
        internal const string ExchangeNameKey = "stockexchange.item.exchange.name";
        internal const string ExchangeDescriptionKey = "stockexchange.item.exchange.description";
        internal const string RecipeDescriptionKey = "stockexchange.recipe.exchange.description";
        internal const string MarketTabNameKey = "stockexchange.tab.market";
        internal const string KeyMarketName = "stockexchange.key.market";
        internal const string KeyChartName = "stockexchange.key.chart";

        internal static void Register(ModContext mod)
        {
            mod.Localization.SetDefaultLanguage("zh-CN");

            Text(mod, TitleKey, "光子证券交易所", "Photon Stock Exchange");
            Text(mod, CoinNameKey, "能量币", "Energy Coin");
            Text(mod, CoinDescriptionKey,
                "星际股票交易所的通用货币。可在不同星系之间低买高卖。",
                "The universal currency of the interstellar stock exchange. Buy low and sell high across star systems.");
            Text(mod, ExchangeNameKey, "光子证券交易所", "Photon Stock Exchange");
            Text(mod, ExchangeDescriptionKey,
                "传送带式证券交易所：两侧进料、中间出料。价格随所在星系不同，并定时刷新。",
                "Belt-fed stock exchange: the side belts feed in, the middle belt outputs. Prices differ per star system and refresh periodically.");
            Text(mod, RecipeDescriptionKey, "建造一座光子证券交易所。", "Build a Photon Stock Exchange.");
            Text(mod, MarketTabNameKey, "证券交易所", "Stock Exchange");
            Text(mod, KeyMarketName, "交易所行情", "Exchange Market");
            Text(mod, KeyChartName, "交易所K线", "Exchange Chart");
        }

        private static void Text(ModContext mod, string key, string zhCn, string enUs)
        {
            mod.Text(key, "zh-CN", zhCn);
            mod.Text(key, "en-US", enUs);
        }
    }
}
