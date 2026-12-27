using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.Gacha.Wuwa;
using Starward.Features.GameLauncher;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace Starward.Features.Gacha.Wuwa;

public sealed partial class WuwaGachaPage : PageBase
{
    private readonly ILogger<WuwaGachaPage> _logger = AppConfig.GetLogger<WuwaGachaPage>();
    private readonly WuwaGachaService _service = AppConfig.GetService<WuwaGachaService>();

    private List<WuwaGachaCardStats>? _allCards;

    public WuwaGachaPage()
    {
        this.InitializeComponent();
    }

    public string PageTitle { get; } = GachaLogService.GetGachaLogText(GameBiz.wuwa);

    public ObservableCollection<WuwaGachaAccount> AccountList { get; set => SetProperty(ref field, value); } = [];

    [ObservableProperty]
    public partial WuwaGachaAccount? SelectedAccount { get; set; }

    partial void OnSelectedAccountChanged(WuwaGachaAccount? value)
    {
        AppConfig.LastWuwaGachaUid = value?.Uid ?? string.Empty;
        UpdateGachaStats(value?.Uid);
    }

    public List<WuwaBannerOption> BannerOptions { get; set => SetProperty(ref field, value); } = [];

    public ObservableCollection<WuwaGachaCardStats> DisplayCards { get; set => SetProperty(ref field, value); } = [];

    public List<WuwaGachaItemEx>? ItemStats { get; set => SetProperty(ref field, value); }

    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        Grid_GachaStats.PointerWheelChanged += Grid_GachaStats_PointerWheelChanged;
        Initialize();
        await RefreshWikiIconsQuietlyAsync();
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
            InitializeBannerOptions();
            ReloadAccounts(AppConfig.LastWuwaGachaUid);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize WuwaGachaPage");
        }
    }

    private void InitializeBannerOptions()
    {
        BannerOptions = WuwaGachaPoolType.SupportedPoolTypes
            .Select(x => new WuwaBannerOption(x))
            .ToList();

        ListView_GachaBanners.SelectionChanged -= ListView_GachaBanners_SelectionChanged;
        ListView_GachaBanners.SelectedItems.Clear();

        string? saved = AppConfig.GetDisplayGachaBanners(GameBiz.wuwa);
        if (!string.IsNullOrWhiteSpace(saved))
        {
            foreach (string raw in saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(raw, out int type)
                    && BannerOptions.FirstOrDefault(x => x.CardPoolType == type) is WuwaBannerOption opt)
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
            string value = string.Join(',', ListView_GachaBanners.SelectedItems.Cast<WuwaBannerOption>().Select(x => x.CardPoolType));
            AppConfig.SetDisplayGachaBanners(GameBiz.wuwa, value);
            UpdateDisplayCards();
        }
        catch { }
    }

    private void ReloadAccounts(string? preferUid = null)
    {
        var accounts = _service.GetAccounts();
        AccountList = new ObservableCollection<WuwaGachaAccount>(accounts);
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
        var selected = ListView_GachaBanners.SelectedItems.Cast<WuwaBannerOption>().ToList();
        if (selected.Count == 0)
        {
            selected = BannerOptions;
        }
        foreach (var opt in selected)
        {
            if (_allCards.FirstOrDefault(x => x.CardPoolType == opt.CardPoolType) is WuwaGachaCardStats card)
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

    private async Task RefreshWikiIconsQuietlyAsync()
    {
        try
        {
            int count = await _service.RefreshWikiIconsAsync(UnloadCancellationToken);
            if (count > 0 && SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Quietly refresh WuWa KuroBBS Wiki icons failed");
        }
    }

    [RelayCommand]
    private void OpenItemStatsPane()
    {
        SplitView_Content.IsPaneOpen = true;
    }

    #region Sync Actions

    [RelayCommand]
    private async Task UpdateFromGameLogAsync()
    {
        try
        {
            string? installPath = GameLauncherService.GetGameInstallPath(CurrentGameId);
            if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_GameNotInstalled);
                return;
            }
            await ExecuteSyncWithProgressAsync((progress, ct) => _service.SyncFromGameLogsAsync(installPath, progress, ct));
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("WuWa log sync canceled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WuWa log sync failed");
            InAppToast.MainWindow?.Warning("无法从本地日志同步", ex.Message);
        }
    }

    [RelayCommand]
    private async Task UpdateFromSavedUrlAsync()
    {
        try
        {
            if (SelectedAccount is null || string.IsNullOrWhiteSpace(SelectedAccount.CachedUrl))
            {
                InAppToast.MainWindow?.Warning(null, "当前账号没有已保存的唤取链接，请先通过游戏日志或手动输入链接同步。");
                return;
            }
            string url = SelectedAccount.CachedUrl;
            await ExecuteSyncWithProgressAsync((progress, ct) => _service.SyncByUrlAsync(url, progress, ct));
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("WuWa saved URL sync canceled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WuWa saved URL sync failed");
            InAppToast.MainWindow?.Warning("已保存的唤取链接可能已过期", ex.Message);
        }
    }

    [RelayCommand]
    private async Task InputUrlAsync()
    {
        try
        {
            var textBox = new TextBox
            {
                PlaceholderText = "粘贴 aki-gm-resources.aki-game.com/aki/gacha/index.html#/record?... 链接",
                AcceptsReturn = false,
                MinWidth = 420,
            };
            var dialog = new ContentDialog
            {
                Title = Lang.GachaLogPage_InputURL,
                Content = textBox,
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(textBox.Text))
            {
                return;
            }
            string url = textBox.Text;
            await ExecuteSyncWithProgressAsync((progress, ct) => _service.SyncByUrlAsync(url, progress, ct));
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("WuWa manual URL sync canceled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WuWa manual URL sync failed");
            InAppToast.MainWindow?.Warning("同步失败", ex.Message);
        }
    }

    private async Task ExecuteSyncWithProgressAsync(Func<IProgress<string>, CancellationToken, Task<(string Uid, int FetchedCount, int AddedCount)>> action)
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
            Message = "正在准备同步鸣潮唤取记录...",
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
            var progress = new Progress<string>(msg => infoBar.Message = msg);
            var (uid, _, _) = await action(progress, cts.Token);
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
            infoBar.Severity = InfoBarSeverity.Error;
            infoBar.Message = ex.Message;
            infoBar.ActionButton = null;
            throw;
        }
    }

    #endregion

    #region Settings Actions

    [RelayCommand]
    private async Task CopyUrlAsync()
    {
        try
        {
            if (SelectedAccount is null || string.IsNullOrWhiteSpace(SelectedAccount.CachedUrl))
            {
                return;
            }
            ClipboardHelper.SetText(SelectedAccount.CachedUrl);
            FontIcon_CopyUrl.Glyph = "\uE8FB";
            await Task.Delay(1000);
            FontIcon_CopyUrl.Glyph = "\uE8C8";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy WuWa gacha URL");
        }
    }

    [RelayCommand]
    private async Task RefreshIconsAsync()
    {
        try
        {
            int count = await _service.RefreshWikiIconsAsync();
            if (SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
            InAppToast.MainWindow?.Success("刷新图标完成", $"已从库街区 Wiki 同步 {count} 条共鸣者与武器图标", 4000);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh WuWa icons failed");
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
            string suggested = $"Starward_Wuwa_Gacha_{SelectedAccount.Uid}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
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
            _logger.LogError(ex, "Export WuWa gacha log");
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
                InAppToast.MainWindow?.Success($"UID {uid}", $"成功导入 {count} 条鸣潮唤取记录", 4000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import WuWa gacha log");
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
                Content = $"确定要删除 UID {SelectedAccount.Uid} 的所有鸣潮唤取记录吗？此操作不可撤销。",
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
            _logger.LogError(ex, "Delete WuWa account");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    #endregion
}
