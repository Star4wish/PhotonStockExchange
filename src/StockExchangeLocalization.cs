using DSPCore;

namespace StockExchange
{
    /// <summary>
    /// DSPCore-owned authoring text. Prototypes, HUD entries and key bindings carry stable keys only;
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
        internal const string KeyTerminalName = "stockexchange.key.terminal";
        internal const string KeyTickerName = "stockexchange.key.ticker";
        internal const string HudTerminalName = "stockexchange.hud.terminal";
        internal const string HudTickerName = "stockexchange.hud.ticker";
        internal const string ProdSellName = "stockexchange.prod.sell";
        internal const string ProdBuyName = "stockexchange.prod.buy";
        internal const string ProdPhotonName = "stockexchange.prod.photon";

        internal static void Register(ModContext mod)
        {
            mod.Localization.SetDefaultLanguage("zh-CN");

            Text(mod, TitleKey, "光子证券交易所", "Photon Stock Exchange");
            Text(mod, CoinNameKey, "能量币", "Energy Coin");
            Text(mod, CoinDescriptionKey,
                "星际证券交易所的通用货币。可在不同星系之间低买高卖。",
                "The universal currency of the interstellar stock exchange. Buy low and sell high across star systems.");
            Text(mod, ExchangeNameKey, "光子证券交易所", "Photon Stock Exchange");
            Text(mod, ExchangeDescriptionKey,
                "传送带式证券交易所：两侧进料、中间出料。支持限价单、1–4 叠集装输出与蓝图配置复制。",
                "Belt-fed stock exchange: side belts feed in, middle belt outputs. Supports limit orders, 1-4x stacked output, and blueprint config copy.");
            Text(mod, RecipeDescriptionKey, "建造一座光子证券交易所。", "Build a Photon Stock Exchange.");
            Text(mod, MarketTabNameKey, "证券交易所", "Stock Exchange");
            Text(mod, KeyTerminalName, "星际金融终端", "Galactic Financial Terminal");
            Text(mod, KeyTickerName, "迷你盯盘浮条", "Mini Ticker Overlay");
            Text(mod, HudTerminalName, "星际金融终端", "Financial Terminal");
            Text(mod, HudTickerName, "迷你盯盘", "Mini Ticker");
            Text(mod, ProdSellName, "卖出能量币", "Sell Energy Coin");
            Text(mod, ProdBuyName, "买入能量币", "Buy Energy Coin");
            Text(mod, ProdPhotonName, "兑换临界光子", "Exchange Critical Photon");
        }

        private static void Text(ModContext mod, string key, string zhCn, string enUs)
        {
            mod.Localization.SetText(key, "zh-CN", zhCn);
            mod.Localization.SetText(key, "en-US", enUs);
        }
    }
}
