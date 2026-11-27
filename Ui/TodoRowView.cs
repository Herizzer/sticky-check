using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace StickyCheck;

/// <summary>
/// 一条待办：圆形勾选框 + 富文本 + 覆盖层（划线用，遮罩宽度从 0 到满，形成“画线”效果）。
/// </summary>
public sealed class TodoRowView : Border
{
    public TodoRowModel Model { get; }
    public bool CompletedMode { get; }

    private readonly CheckCircle _circle;
    private readonly TextBlock _text;
    private readonly TextBlock _strikeText;
    private readonly Border _strikeHost;
    private bool _animating;

    public TodoRowView(TodoRowModel model, bool completedMode, Action<TodoRowModel> onToggle)
    {
        Model = model;
        CompletedMode = completedMode;

        CornerRadius = new CornerRadius(8);
        Background = Brushes.Transparent;
        Padding = new Thickness(2, 5, 6, 6);
        Cursor = System.Windows.Input.Cursors.Hand;
        ClipToBounds = true;
        SnapsToDevicePixels = true;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _circle = new CheckCircle
        {
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(1, 2, 9, 0),
        };

        var textHost = new Grid { ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };

        _text = new TextBlock
        {
            FontFamily = Palette.UiFont,
            FontSize = 13,
            LineHeight = 21,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Foreground = new SolidColorBrush(completedMode ? Color.FromRgb(0x8C, 0x7B, 0x4E) : Palette.Ink),
            TextWrapping = TextWrapping.Wrap,
            SnapsToDevicePixels = true,
        };
        Palette.FillInlines(_text, model.Spans);

        _strikeText = new TextBlock
        {
            FontFamily = Palette.UiFont,
            FontSize = 13,
            LineHeight = 21,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Foreground = new SolidColorBrush(Palette.Strike),
            TextWrapping = TextWrapping.Wrap,
            TextDecorations = TextDecorations.Strikethrough,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        Palette.FillInlines(_strikeText, model.Spans);

        _strikeHost = new Border
        {
            Background = Brushes.Transparent,
            Child = _strikeText,
            ClipToBounds = true,
            IsHitTestVisible = false,
            Visibility = completedMode ? Visibility.Visible : Visibility.Collapsed,
        };

        textHost.Children.Add(_text);
        textHost.Children.Add(_strikeHost);

        Grid.SetColumn(_circle, 0);
        Grid.SetColumn(textHost, 1);
        grid.Children.Add(_circle);
        grid.Children.Add(textHost);
        Child = grid;

        if (completedMode)
        {
            Opacity = 0.6;
            _circle.SetCheckedImmediately(true);
        }

        var hoverBrush = new SolidColorBrush(Color.FromArgb(0x62, 0xFF, 0xFF, 0xFF));
        hoverBrush.Freeze();
        MouseEnter += (_, __) => Background = hoverBrush;
        MouseLeave += (_, __) => Background = Brushes.Transparent;

        MouseLeftButtonUp += (_, e) =>
        {
            if (_animating) return;
            onToggle(model);
            e.Handled = true;
        };
    }

    /// <summary>勾选动画：对号回弹 → 划线条从左向右长出 → 文字变灰 → 整行渐隐收起。</summary>
    public void PlayComplete(Action onFinished)
    {
        _animating = true;
        _circle.PlayCheck();

        var host = (FrameworkElement)_strikeHost.Parent;
        double w = Math.Max(host.ActualWidth, 8);
        double h = Math.Max(host.ActualHeight, 18);

        // 只在播放动画时安装“擦出”遮罩；静态状态一律不裁剪，避免尺寸事件把线裁没
        var clip = new RectangleGeometry(new Rect(0, 0, 0, h));
        _strikeHost.Clip = clip;
        _strikeHost.Visibility = Visibility.Visible;

        var draw = new RectAnimation(new Rect(0, 0, 0, h), new Rect(0, 0, w + 2, h),
                                     TimeSpan.FromMilliseconds(360))
        {
            BeginTime = TimeSpan.FromMilliseconds(40),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        clip.BeginAnimation(RectangleGeometry.RectProperty, draw);

        if (_text.Foreground is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(Color.FromRgb(0x8C, 0x7B, 0x4E), TimeSpan.FromMilliseconds(320))
                {
                    BeginTime = TimeSpan.FromMilliseconds(60),
                });
        }

        double height = ActualHeight;
        Height = height;
        const double delay = 320;

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
        };
        var collapse = new DoubleAnimation(0, TimeSpan.FromMilliseconds(280))
        {
            BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        collapse.Completed += (_, __) =>
        {
            _animating = false;
            onFinished();
        };
        BeginAnimation(HeightProperty, collapse);
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>撤销后重新出现：淡入 + 轻微上浮。</summary>
    public void PlayAppear()
    {
        Opacity = 0;
        var transform = new TranslateTransform(0, 7);
        RenderTransform = transform;
        var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        var slide = new DoubleAnimation(0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(OpacityProperty, fade);
        transform.BeginAnimation(TranslateTransform.YProperty, slide);
    }
}
