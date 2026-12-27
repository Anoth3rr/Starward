using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.Gacha.SilverPalace;
using Starward.Features.GameLauncher;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace Starward.Features.Gacha.SilverPalace;

public sealed partial class SilverPalaceGachaPage : PageBase
{
    private readonly ILogger<SilverPalaceGachaPage> _logger = AppConfig.GetLogger<SilverPalaceGachaPage>();
    private readonly SilverPalaceGachaService _service = AppConfig.GetService<SilverPalaceGachaService>();

    private List<SilverPalaceGachaCardStats>? _allCards;

    public SilverPalaceGachaPage()
    {
        this.InitializeComponent();
    }

    public string PageTitle { get; } = GachaLogService.GetGachaLogText(GameBiz.silverpalace);

    public ObservableCollection<SilverPalaceGachaAccount> AccountList { get; set => SetProperty(ref field, value); } = [];

    [ObservableProperty]
    public partial SilverPalaceGachaAccount? SelectedAccount { get; set; }

    partial void OnSelectedAccountChanged(SilverPalaceGachaAccount? value)
    {
        AppConfig.LastSilverPalaceGachaUid = value?.Uid ?? string.Empty;
        UpdateGachaStats(value?.Uid);
    }

    public List<SilverPalaceBannerOption> BannerOptions { get; set => SetProperty(ref field, value); } = [];

    public ObservableCollection<SilverPalaceGachaCardStats> DisplayCards { get; set => SetProperty(ref field, value); } = [];

    public List<SilverPalaceGachaItemEx>? ItemStats { get; set => SetProperty(ref field, value); }

    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        Grid_GachaStats.PointerWheelChanged += Grid_GachaStats_PointerWheelChanged;
        Initialize();
        await RefreshIconsQuietlyAsync();
    }

    protected override void OnUnloaded()
    {
        Grid_GachaStats.PointerWheelChanged -= Grid_GachaStats_PointerWheelChanged;
        ListView_GachaBanners.SelectionChanged -= ListView_GachaBanners_SelectionChanged;
        DisplayCards.Clear();
        ItemStats = null;
    }

    private void Initialize()
    {
        try
        {
            _service.EnsureBuiltinIcons();
            InitializeBannerOptions();
            ReloadAccounts(AppConfig.LastSilverPalaceGachaUid);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize SilverPalaceGachaPage");
        }
    }

    private void InitializeBannerOptions()
    {
        BannerOptions = SilverPalaceGachaPoolType.SupportedPoolIds
            .Select(x => new SilverPalaceBannerOption(x))
            .ToList();

        ListView_GachaBanners.SelectionChanged -= ListView_GachaBanners_SelectionChanged;
        ListView_GachaBanners.SelectedItems.Clear();

        string? saved = AppConfig.GetDisplayGachaBanners(GameBiz.silverpalace);
        if (!string.IsNullOrWhiteSpace(saved))
        {
            foreach (string raw in saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (BannerOptions.FirstOrDefault(x => string.Equals(x.PoolId, raw, StringComparison.Ordinal)) is SilverPalaceBannerOption opt)
                {
                    ListView_GachaBanners.SelectedItems.Add(opt);
                }
            }
        }
        if (ListView_GachaBanners.SelectedItems.Count == 0)
        {
            foreach (var opt in BannerOptions)
            {
                ListView_GachaBanners.SelectedItems.Add(opt);
            }
        }
        ListView_GachaBanners.SelectionChanged += ListView_GachaBanners_SelectionChanged;
    }

    private void ListView_GachaBanners_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            string value = string.Join(',', ListView_GachaBanners.SelectedItems.Cast<SilverPalaceBannerOption>().Select(x => x.PoolId));
            AppConfig.SetDisplayGachaBanners(GameBiz.silverpalace, value);
            UpdateDisplayCards();
        }
        catch { }
    }

    private void ReloadAccounts(string? preferUid = null)
    {
        var accounts = _service.GetAccounts();
        AccountList = new ObservableCollection<SilverPalaceGachaAccount>(accounts);
        if (accounts.Count == 0)
        {
            SelectedAccount = null;
            StackPanel_Empty.Visibility = Visibility.Visible;
            return;
        }
        SelectedAccount = accounts.FirstOrDefault(x => string.Equals(x.Uid, preferUid, StringComparison.Ordinal))
            ?? accounts[0];
    }

    private void UpdateGachaStats(string? uid)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(uid))
            {
                _allCards = null;
                DisplayCards.Clear();
                ItemStats = null;
                StackPanel_Empty.Visibility = Visibility.Visible;
                return;
            }
            (_allCards, ItemStats) = _service.GetGachaStats(uid);
            UpdateDisplayCards();
            StackPanel_Empty.Visibility = DisplayCards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UpdateGachaStats");
        }
    }

    private void UpdateDisplayCards()
    {
        DisplayCards.Clear();
        if (_allCards is null || _allCards.Count == 0)
        {
            return;
        }
        var selected = ListView_GachaBanners.SelectedItems.Cast<SilverPalaceBannerOption>().ToList();
        if (selected.Count == 0)
        {
            selected = BannerOptions;
        }
        foreach (var opt in selected)
        {
            if (_allCards.FirstOrDefault(x => string.Equals(x.PoolId, opt.PoolId, StringComparison.Ordinal)) is SilverPalaceGachaCardStats card)
            {
                DisplayCards.Add(card);
            }
        }
    }

    private void UpdateGachaStatsCardLayout()
    {
        try
        {
            int count = ItemsControl_GachaStats.Items.Count;
            if (count > 0)
            {
                double width = (ScrollViewer_GachaStats.ActualWidth - 40 - (count - 1) * 12) / count;
                width = Math.Clamp(width, 276, double.MaxValue);
                for (int i = 0; i < count; i++)
                {
                    if (ItemsControl_GachaStats.ContainerFromIndex(i) is ContentPresenter presenter)
                    {
                        presenter.Width = width;
                    }
                }
            }
        }
        catch { }
    }

    private void GachaStatsCard_Loaded(object sender, RoutedEventArgs e) => UpdateGachaStatsCardLayout();

    private void GachaStatsCard_Unloaded(object sender, RoutedEventArgs e) => UpdateGachaStatsCardLayout();

    private void Grid_GachaStats_PointerWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var properties = e.GetCurrentPoint(Grid_GachaStats).Properties;
        if (properties.IsHorizontalMouseWheel || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            var delta = properties.MouseWheelDelta;
            ScrollViewer_GachaStats.ChangeView(ScrollViewer_GachaStats.HorizontalOffset - delta, null, null);
            e.Handled = true;
        }
    }

    private async Task RefreshIconsQuietlyAsync()
    {
        try
        {
            int count = await _service.RefreshIconsAsync(UnloadCancellationToken);
            if (count > 0 && SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Quietly refresh SilverPalace icons failed");
        }
    }

    [RelayCommand]
    private void OpenItemStatsPane()
    {
        SplitView_Content.IsPaneOpen = true;
    }

    #region Sync Actions

    [RelayCommand]
    private async Task SyncFromLocalSessionAsync()
    {
        var cts = new CancellationTokenSource();
        var cancelBtn = new Button
        {
            Content = Lang.Common_Cancel,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var infoBar = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            Background = Application.Current.Resources["CustomAcrylicBrush"] as Brush,
            ActionButton = cancelBtn,
            Message = "正在准备同步白银之城破幕记录...",
        };
        cancelBtn.Click += (_, _) =>
        {
            cts.Cancel();
            infoBar.Message = Lang.GachaLogPage_OperationCanceled;
            infoBar.ActionButton = null;
        };
        InAppToast.MainWindow?.Show(infoBar);

        try
        {
            string? installPath = GameLauncherService.GetGameInstallPath(CurrentGameId);
            var progress = new Progress<string>(msg => infoBar.Message = msg);
            var (uid, _, _) = await _service.SyncFromLocalSessionAsync(installPath, progress, cts.Token);
            infoBar.Title = $"UID {uid}";
            infoBar.Severity = InfoBarSeverity.Success;
            infoBar.ActionButton = null;
            ReloadAccounts(uid);
            UpdateGachaStats(uid);
        }
        catch (OperationCanceledException)
        {
            infoBar.Message = Lang.GachaLogPage_OperationCanceled;
            infoBar.ActionButton = null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SilverPalace sync failed");
            infoBar.Severity = InfoBarSeverity.Error;
            infoBar.Message = ex.Message;
            infoBar.ActionButton = null;
        }
    }

    #endregion

    #region Settings Actions

    [RelayCommand]
    private async Task RefreshIconsAsync()
    {
        try
        {
            int count = await _service.RefreshIconsAsync();
            if (SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
            InAppToast.MainWindow?.Success("刷新图标完成", $"已同步 {count} 条角色与动机图标映射", 4000);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh SilverPalace icons failed");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    [RelayCommand]
    private async Task ExportGachaLogAsync(string? format)
    {
        try
        {
            if (SelectedAccount is null)
            {
                return;
            }
            bool isExcel = string.Equals(format, "excel", StringComparison.OrdinalIgnoreCase);
            string ext = isExcel ? ".xlsx" : ".json";
            string suggested = $"Starward_SilverPalace_Gacha_{SelectedAccount.Uid}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
            string? file = await FileDialogHelper.OpenSaveFileDialogAsync(
                this.XamlRoot,
                suggested,
                isExcel ? [("Excel", ".xlsx")] : [("JSON", ".json")]);
            if (!string.IsNullOrWhiteSpace(file))
            {
                await _service.ExportGachaLogAsync(SelectedAccount.Uid, file, format ?? "json");
                InAppToast.MainWindow?.Success("导出成功", file, 4000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export SilverPalace gacha log");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    [RelayCommand]
    private async Task ImportGachaLogAsync()
    {
        try
        {
            string? file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot, [("JSON", ".json")]);
            if (!string.IsNullOrWhiteSpace(file))
            {
                var (uid, count) = _service.ImportGachaLog(file);
                ReloadAccounts(uid);
                UpdateGachaStats(uid);
                InAppToast.MainWindow?.Success($"UID {uid}", $"成功导入 {count} 条白银之城破幕记录", 4000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import SilverPalace gacha log");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    [RelayCommand]
    private async Task DeleteAccountAsync()
    {
        try
        {
            if (SelectedAccount is null)
            {
                return;
            }
            var dialog = new ContentDialog
            {
                Title = Lang.GachaLogPage_DeleteRecords,
                Content = $"确定要删除 UID {SelectedAccount.Uid} 的所有白银之城破幕记录吗？此操作不可撤销。",
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                _service.DeleteAccount(SelectedAccount.Uid);
                ReloadAccounts();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete SilverPalace account");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    #endregion
}
