using SamplePlugin.Services;

namespace SamplePlugin.Windows.Pages;

/// <summary>One page of the app window, drawn into its scrolling content area.</summary>
internal abstract class AppPage
{
    protected AppPage(Plugin plugin)
    {
        Plugin = plugin;
        Configuration = plugin.Configuration;
    }

    protected Plugin Plugin { get; }

    protected Configuration Configuration { get; }

    protected string T(string key) => Localization.Get(Configuration.UiLanguage, key);

    /// <summary>Called when the page comes into view.</summary>
    public virtual void OnShown() { }

    public abstract void Draw();
}
