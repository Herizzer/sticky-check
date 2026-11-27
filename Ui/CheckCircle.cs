using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace StickyCheck;

/// <summary>圆形勾选框：对号是画出来的，勾选时圆环填色 + 对号回弹。</summary>
public sealed class CheckCircle : Grid
{
    private readonly Border _ring;
    private readonly Border _fill;
    private readonly Path _check;

    public const double Size = 18;

    public CheckCircle()
    {
        Width = Size;
        Height = Size;
        SnapsToDevicePixels = true;

        _ring = new Border
        {
            CornerRadius = new CornerRadius(Size / 2),
            BorderThickness = new Thickness(1.4),
            BorderBrush = Palette.RingBrush,
            Background = Brushes.Transparent,
        };

        _fill = new Border
        {
            CornerRadius = new CornerRadius(Size / 2),
            Background = Palette.AccentBrush,
            Opacity = 0,
        };

        _check = Palette.CheckPath(12, Brushes.White);
        _check.Opacity = 0;
        _check.RenderTransformOrigin = new Point(0.5, 0.5);
        _check.RenderTransform = new ScaleTransform(0.4, 0.4);

        Children.Add(_ring);
        Children.Add(_fill);
        Children.Add(_check);
    }

    public void SetCheckedImmediately(bool value)
    {
        _fill.Opacity = value ? 1 : 0;
        _check.Opacity = value ? 1 : 0;
        _ring.BorderBrush = value ? Palette.AccentBrush : Palette.RingBrush;
        if (_check.RenderTransform is ScaleTransform st) { st.ScaleX = 1; st.ScaleY = 1; }
    }

    public void PlayCheck()
    {
        _fill.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _ring.BorderBrush = Palette.AccentBrush;

        var scale = (ScaleTransform)_check.RenderTransform;
        var easy = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.55 };
        var pop = new DoubleAnimation(1, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(60),
            EasingFunction = easy,
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        _check.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120))
        {
            BeginTime = TimeSpan.FromMilliseconds(40),
        });
    }

    public void PlayUncheck()
    {
        _fill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        _check.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(100)));
        _ring.BorderBrush = Palette.RingBrush;
    }
}
