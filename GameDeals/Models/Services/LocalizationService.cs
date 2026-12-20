using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace GameDeals.Services;

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private string _language = "ru";

    private readonly Dictionary<string, (string Ru, string En)> _strings = new()
    {
        ["WindowTitle"] = ("GameDeals — скидки и раздачи игр", "GameDeals — game deals & freebies"),
        ["Tagline"] = ("скидки и раздачи", "deals & freebies"),
        ["Menu"] = ("МЕНЮ", "MENU"),
        ["AllDeals"] = ("Все скидки", "All deals"),
        ["Free"] = ("Бесплатно", "Free"),
        ["Refresh"] = ("Обновить", "Refresh"),
        ["Settings"] = ("Параметры", "Settings"),
        ["Region"] = ("РЕГИОН", "REGION"),
        ["Main"] = ("Главная", "Home"),
        ["AllStores"] = ("Все магазины", "All stores"),
        ["Steam"] = ("Steam", "Steam"),
        ["EpicGamesStore"] = ("Epic Games Store", "Epic Games Store"),
        ["SearchPlaceholder"] = ("Найти игру...", "Search games..."),
        ["LoadingDeals"] = ("Загрузка всех скидок...", "Loading all deals..."),
        ["Loading"] = ("Загрузка", "Loading"),
        ["NothingFound"] = ("Ничего не найдено", "Nothing found"),
        ["StoreInfoTitle"] = ("Все скидки магазинов", "All store deals"),
        ["StoreInfoSubtitle"] = ("Цены в валюте выбранного региона", "Prices in selected region currency"),
        ["DealsCountFormat"] = ("{0} предложений", "{0} offers"),
        ["SettingsTitle"] = ("Параметры", "Settings"),
        ["LanguageLabel"] = ("Язык приложения", "Application language"),
        ["ThemeLabel"] = ("Тема оформления", "Theme"),
        ["Theme_Dark"] = ("Тёмная", "Dark"),
        ["Theme_Light"] = ("Светлая", "Light"),
        ["Back"] = ("← Назад", "← Back"),
        ["OpenInSteam"] = ("Открыть в Steam →", "Open in Steam →"),
        ["PriceAnalysis"] = ("Анализ цены", "Price analysis"),
        ["Discount"] = ("Скидка", "Discount"),
        ["ReviewsAndScores"] = ("Оценки и отзывы", "Ratings & reviews"),
        ["ReviewsSteam"] = ("Отзывы Steam", "Steam reviews"),
        ["AboutGame"] = ("Об игре", "About game"),
        ["Screenshots"] = ("Скриншоты", "Screenshots"),
        ["MetacriticLabel"] = ("Metacritic", "Metacritic"),
        ["CriticsScore"] = ("Оценка критиков", "Critics score"),
        ["EpicBrokenTitle"] = ("Epic Games Store недоступен", "Epic Games Store is unavailable"),
        ["EpicBrokenMessage"] = ("Раздел Epic Games временно не работает. Мы уже чиним его — загляните позже.", "Epic Games section is temporarily broken. We're fixing it — check back later."),
        ["Close"] = ("Закрыть", "Close"),
        ["GoodGameMessage"] = ("Желаем хорошей игры :)", "Enjoy the game :)"),
        ["Region_RU"] = ("Россия (RU)", "Russia (RU)"),
        ["Region_KZ"] = ("Казахстан (KZ)", "Kazakhstan (KZ)"),
        ["Region_US"] = ("США (US)", "United States (US)"),
        ["Region_CA"] = ("Канада (CA)", "Canada (CA)"),
        ["Region_DE"] = ("Германия (DE)", "Germany (DE)"),
        ["Region_FR"] = ("Франция (FR)", "France (FR)"),
        ["Region_BR"] = ("Бразилия (BR)", "Brazil (BR)"),
        ["Region_IN"] = ("Индия (IN)", "India (IN)"),
        ["Region_CN"] = ("Китай (CN)", "China (CN)"),
        ["Region_JP"] = ("Япония (JP)", "Japan (JP)")
    };

    public string Language
    {
        get => _language;
        set
        {
            if (_language == value) return;
            _language = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        }
    }

    public string this[string key] =>
        _strings.TryGetValue(key, out var v)
            ? (Language == "en" ? v.En : v.Ru)
            : key;

    public event PropertyChangedEventHandler? PropertyChanged;
}