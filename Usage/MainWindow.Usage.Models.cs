#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DSHGuard.Unified;

namespace DSHGuard;

public partial class MainWindow
{
    private void RenderUsageModelsSection(DshUsageStats.UsageSnapshot snap)
    {
        if (snap.Models.Count == 0)
        {
            UsageRoot.Children.Add(DshWidgets.Card(
                DshWidgets.Text("当前时间范围内暂无模型用量数据。", 12.5, DshWidgets.TextSecondary)));
            return;
        }

        foreach (var m in snap.Models)
        {
            var stack = new StackPanel();
            var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new Grid();
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nameTb = DshWidgets.Text(m.Model, 12.5, DshWidgets.TextPrimary, FontWeights.SemiBold);
            nameTb.ToolTip = m.Model;
            Grid.SetColumn(nameTb, 0);
            left.Children.Add(nameTb);
            if (!string.IsNullOrEmpty(m.Provider))
            {
                var pBadge = DshWidgets.Badge(m.Provider, DshWidgets.Accent);
                pBadge.Margin = new Thickness(6, 0, 8, 0);
                Grid.SetColumn(pBadge, 1);
                left.Children.Add(pBadge);
            }
            Grid.SetColumn(left, 0);
            head.Children.Add(left);

            var rightTb = DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture,
                    $"{DshUsageStats.FormatCompactTokens(m.TotalTokens)} · {m.SharePct:0.0}% · {snap.CurrencySymbol}{m.Cost:0.00}"),
                11.5, DshWidgets.TextPrimary, FontWeights.SemiBold);
            Grid.SetColumn(rightTb, 1);
            head.Children.Add(rightTb);
            stack.Children.Add(head);

            var track = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(0, 0, 0, 6),
            };
            DshWidgets.BindToken(track, Border.BackgroundProperty, "Brush.Surface.Track", Color.FromArgb(0x30, 0x38, 0x3A, 0x45));
            var fillRatio = Math.Clamp(m.SharePct / 100.0, 0.02, 1.0);
            var barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fillRatio, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1.0 - fillRatio), GridUnitType.Star) });
            var fill = new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
            };
            Grid.SetColumn(fill, 0);
            barGrid.Children.Add(fill);
            track.Child = barGrid;
            stack.Children.Add(track);

            var detail = DshWidgets.Text(
                string.Create(CultureInfo.InvariantCulture,
                    $"请求 {m.Requests:N0} · 新增输入 {DshUsageStats.FormatCompactTokens(m.Input)} · 输出 {DshUsageStats.FormatCompactTokens(m.Output)} · 缓存命中 {DshUsageStats.FormatCompactTokens(m.CacheRead)} ({m.CacheHitRate:0.0}%)"),
                11, DshWidgets.TextTertiary, wrap: true);
            stack.Children.Add(detail);

            UsageRoot.Children.Add(DshWidgets.Card(stack, new Thickness(0, 0, 8, 6)));
        }
    }
}
