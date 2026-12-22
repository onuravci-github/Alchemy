using System.Windows.Markup;

namespace Alchemy;

/// <summary>XAML: <c>Text="{l:T main.addFiles}"</c></summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) { Key = key; }
    [ConstructorArgument("key")] public string Key { get; set; }
    public override object ProvideValue(IServiceProvider sp) => Loc.T(Key);
}
