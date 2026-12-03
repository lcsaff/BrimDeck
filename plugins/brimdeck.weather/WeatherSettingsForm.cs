using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.DesktopContracts;
using System.Windows;
namespace BrimDeck.Weather;
public sealed partial class WeatherPlugin
{
    private FrameworkElement SettingsForm(IWeatherViewHost host,DesktopViewRequest request)
    {
        if(_context is not {} context||request.Controls is not {} controls)return new System.Windows.Controls.StackPanel();
        var settings=_desktop?.Settings.Copy()??new DeckSettings();
        settings.Weather=host.Preferences.Copy();settings.WeatherCities=host.Cities.ToList();settings.WeatherSelected=host.Selected;
        void Save(JsonObject patch)
        {
            var saved=context.ReadSettings(null)?.AsObject()??new JsonObject();
            foreach(var (key,value) in patch)
            {
                if(value is JsonObject next&&saved[key] is JsonObject prior&&key=="Weather")
                {

                    foreach(var (property,entry) in next)prior[property]=entry?.DeepClone();
                }
                else saved[key]=value?.DeepClone();
            }
            context.WriteSettings(null,saved);
        }
        void Changed(){UpdateBackground();foreach(var view in _views.ToArray())view.ReloadSettings();SelectionUpdated?.Invoke();}
        var presenter=new WeatherSettingsView(host,controls,settings,Save,Changed,id=>_desktop?.OpenSettings(id,null),context.Lifetime);
        var form=presenter.Build();
        if(request.Group=="CitySearch")form.Loaded+=(_,_)=>presenter.OpenWeatherAddCity();
        return form;
    }
}
