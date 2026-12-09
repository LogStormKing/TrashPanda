using System.Windows.Markup;
using TrashPanda.Core.Localization;

namespace TrashPanda.App.Localization;

/// <summary>XAML'de çevrilebilir metin: Text="{l:T 'Ana sayfa'}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string text) => Text = text;

    [ConstructorArgument("text")]
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Text);
}
