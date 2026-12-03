using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck.Weather;

internal sealed class WeatherPanelHost(IDesktopPlatform desktop, IPanelControls controls) : IWeatherViewHost
{
    public bool Offline => desktop.Offline;
    public WeatherSettings Preferences => desktop.Settings.Weather;
    public List<City> Cities => desktop.Settings.WeatherCities;
    public int Selected { get => desktop.Settings.WeatherSelected; set => desktop.Settings.WeatherSelected = value; }
    public void Save() => desktop.Save();
    public void OpenSettings(bool addCity = false) => desktop.OpenSettings("brimdeck.weather.settings", addCity ? "CitySearch" : null);
    public IPanelControls Controls => controls;
}
