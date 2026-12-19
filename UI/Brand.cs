using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Alchemy;

/// <summary>The app's icon and logo, loaded from the shipped files (app.ico, Assets\Alchemy-512.png).</summary>
public static class Brand
{
    static BitmapSource _logo;
    static ImageSource _icon;

    /// <summary>512 px logo for in-app use; WPF scales it down.</summary>
    public static BitmapSource Logo => _logo ??= Load("pack://application:,,,/Assets/Alchemy-512.png");

    /// <summary>Window icon (all sizes of app.ico, so the taskbar picks the right one).</summary>
    public static ImageSource WindowIcon => _icon ??= BitmapFrame.Create(new Uri("pack://application:,,,/app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);

    static BitmapSource Load(string uri)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.UriSource = new Uri(uri);
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.EndInit();
        b.Freeze();
        return b;
    }

    /// <summary>The logo as an element that fills its container.</summary>
    public static FrameworkElement LogoImage()
    {
        var img = new Image { Source = Logo, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }
}
