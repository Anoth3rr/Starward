using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.Gacha.Endfield;
using Starward.Features.ViewHost;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace Starward.Features.Gacha.Endfield;

public sealed partial class EndfieldGachaPage : PageBase
{
    private readonly ILogger<EndfieldGachaPage> _logger = AppConfig.GetLogger<EndfieldGachaPage>();
    private readonly EndfieldGachaService _service = AppConfig.GetService<EndfieldGachaService>();

    private List<EndfieldGachaCardStats>? _allCards;

    public EndfieldGachaPage()
    {
        this.InitializeComponent();
    }

    public string PageTitle { get; } = GachaLogService.GetGachaLogText(GameBiz.endfield);

    public ObservableCollection<EndfieldGachaAccount> AccountList { get; set => SetProperty(ref field, value); } = [];

    [ObservableProperty]
    public partial EndfieldGachaAccount? SelectedAccount { get; set; }

    partial void OnSelectedAccountChanged(EndfieldGachaAccount? value)
    {
        AppConfig.LastEndfieldGachaUid = value?.Uid ?? string.Empty;
        UpdateGachaStats(value?.Uid);
    }

    public List<EndfieldBannerOption> BannerOptions { get; set => SetProperty(ref field, value); } = [];

    public ObservableCollection<EndfieldGachaCardStats> DisplayCards { get; set => SetProperty(ref field, value); } = [];

    public List<EndfieldGachaItemEx>? ItemStats { get; set => SetProperty(ref field, value); }

    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        Grid_GachaStats.PointerWheelChanged += Grid_GachaStats_PointerWheelChanged;
        Initialize();
        await RefreshCommunityIconsQuietlyAsync();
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
            ReloadAccounts(AppConfig.LastEndfieldGachaUid);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize EndfieldGachaPage");
        }
    }

    private void InitializeBannerOptions()
    {
        BannerOptions = EndfieldGachaPoolType.DisplayPoolOrder
            .Select(x => new EndfieldBannerOption(x))
            .ToList();

        ListView_GachaBanners.SelectionChanged -= ListView_GachaBanners_SelectionChanged;
        ListView_GachaBanners.SelectedItems.Clear();

        string? saved = AppConfig.GetDisplayGachaBanners(GameBiz.endfield);
        if (!string.IsNullOrWhiteSpace(saved))
        {
            foreach (string key in saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (BannerOptions.FirstOrDefault(x => string.Equals(x.PoolType, key, StringComparison.Ordinal)) is EndfieldBannerOption opt)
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
            string value = string.Join(',', ListView_GachaBanners.SelectedItems.Cast<EndfieldBannerOption>().Select(x => x.PoolType));
            AppConfig.SetDisplayGachaBanners(GameBiz.endfield, value);
            UpdateDisplayCards();
        }
        catch { }
    }

    private void ReloadAccounts(string? preferUid = null)
    {
        var accounts = _service.GetAccounts();
        AccountList = new ObservableCollection<EndfieldGachaAccount>(accounts);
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
        var selected = ListView_GachaBanners.SelectedItems.Cast<EndfieldBannerOption>().ToList();
        if (selected.Count == 0)
        {
            selected = BannerOptions;
        }
        foreach (var opt in selected)
        {
            if (_allCards.FirstOrDefault(x => string.Equals(x.PoolType, opt.PoolType, StringComparison.Ordinal)) is EndfieldGachaCardStats card)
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
                width = Math.Clamp(width, 280, double.MaxValue);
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

    private async Task RefreshCommunityIconsQuietlyAsync()
    {
        try
        {
            int count = await _service.RefreshGachaIconsAsync(cancellationToken: UnloadCancellationToken);
            if (count > 0 && SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Quietly refresh Endfield icons failed");
        }
    }

    [RelayCommand]
    private void OpenItemStatsPane()
    {
        SplitView_Content.IsPaneOpen = true;
    }

    #region 3 Sync Methods

    /// <summary>
    /// 方式 1：内置 WebView2 登录鹰角通行证并同步（支持自动获取森空岛图标）。
    /// </summary>
    [RelayCommand]
    private async Task SyncViaLoginAsync(string? param = null)
    {
        try
        {
            var loginWin = new EndfieldLoginWindow
            {
                ParentWindowHandle = MainWindow.Current.WindowHandle,
            };
            string? hgToken = await loginWin.LoginAsync();
            if (string.IsNullOrWhiteSpace(hgToken))
            {
                return;
            }

            var (oauthToken, roles, sklandCred) = await _service.ResolveRolesFromHgTokenAsync(hgToken);
            if (roles.Count == 0)
            {
                InAppToast.MainWindow?.Warning(null, "未在该鹰角通行证下查询到《明日方舟：终末地》国服角色。");
                return;
            }

            EndfieldBoundRole? targetRole = roles.Count == 1 ? roles[0] : await PickBoundRoleAsync(roles);
            if (targetRole is null)
            {
                return;
            }

            var session = await _service.CreateSessionFromBoundRoleAsync(oauthToken, targetRole, sklandCred);
            await ExecuteSyncWithProgressAsync(session, fullSync: param is "all");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Endfield login sync canceled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Endfield sync via login failed");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    /// <summary>
    /// 方式 2：从本地 HGWebview.log 扫描链接并同步。
    /// </summary>
    [RelayCommand]
    private async Task UpdateFromLocalLogAsync(string? param = null)
    {
        try
        {
            var session = await _service.ResolveSessionFromLocalLogAsync();
            await ExecuteSyncWithProgressAsync(session, fullSync: param is "all");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Endfield local log sync canceled");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Endfield local log sync failed");
            InAppToast.MainWindow?.Warning("无法从本地日志同步", ex.Message);
        }
    }

    /// <summary>
    /// 方式 2 扩展：使用当前账号已缓存的 URL / u8_token 更新。
    /// </summary>
    [RelayCommand]
    private async Task UpdateFromSavedUrlAsync()
    {
        try
        {
            if (SelectedAccount is null || string.IsNullOrWhiteSpace(SelectedAccount.CachedUrl))
            {
                InAppToast.MainWindow?.Warning(null, "当前账号没有已保存的寻访链接或 Token，请重新登录或扫描日志。");
                return;
            }
            var session = await _service.ResolveSessionFromUrlOrTokenAsync(SelectedAccount.CachedUrl);
            await ExecuteSyncWithProgressAsync(session, fullSync: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Endfield saved URL sync failed");
            InAppToast.MainWindow?.Warning("凭证已过期或无效", ex.Message);
        }
    }

    /// <summary>
    /// 方式 3：手动输入寻访 URL 或 u8_token。
    /// </summary>
    [RelayCommand]
    private async Task InputUrlOrTokenAsync()
    {
        try
        {
            var textBox = new TextBox
            {
                PlaceholderText = "粘贴 ef-webview.hypergryph.com 链接或 u8_token",
                AcceptsReturn = false,
                MinWidth = 420,
            };
            var dialog = new ContentDialog
            {
                Title = "输入寻访链接或 u8_token",
                Content = textBox,
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(textBox.Text))
            {
                return;
            }

            var session = await _service.ResolveSessionFromUrlOrTokenAsync(textBox.Text);
            await ExecuteSyncWithProgressAsync(session, fullSync: false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Endfield manual input sync failed");
            InAppToast.MainWindow?.Warning("同步失败", ex.Message);
        }
    }

    private async Task ExecuteSyncWithProgressAsync(EndfieldAuthSession session, bool fullSync)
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
            Message = "正在准备同步终末地寻访记录...",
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
            var (uid, _, _) = await _service.SyncGachaRecordsAsync(session, fullSync, progress, cts.Token);
            infoBar.Title = string.IsNullOrWhiteSpace(session.Nickname) ? $"UID {uid}" : $"{session.Nickname} ({uid})";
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

    private async Task<EndfieldBoundRole?> PickBoundRoleAsync(List<EndfieldBoundRole> roles)
    {
        var items = roles.Select(r => new { Role = r, Display = $"{r.Nickname} ({r.RoleId}) | {r.ServerName}" }).ToList();
        var combo = new ComboBox
        {
            MinWidth = 380,
            ItemsSource = items,
            DisplayMemberPath = "Display",
            SelectedIndex = Math.Max(0, roles.FindIndex(r => r.IsDefault)),
        };
        var dialog = new ContentDialog
        {
            Title = "选择终末地角色",
            Content = combo,
            PrimaryButtonText = Lang.Common_Confirm,
            SecondaryButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || combo.SelectedIndex < 0)
        {
            return null;
        }
        return roles[combo.SelectedIndex];
    }

    #endregion

    #region Settings Actions

    [RelayCommand]
    private async Task RefreshIconsAsync()
    {
        try
        {
            int count = await _service.RefreshGachaIconsAsync(
                roleId: SelectedAccount?.Uid,
                serverId: SelectedAccount?.ServerId ?? "1");
            if (SelectedAccount is not null)
            {
                UpdateGachaStats(SelectedAccount.Uid);
            }
            InAppToast.MainWindow?.Success("刷新图标完成", $"已同步 {count} 条干员与武器元数据（社区 + 森空岛）", 4000);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh Endfield icons failed");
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
            string suggested = $"Starward_Endfield_Gacha_{SelectedAccount.Uid}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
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
            _logger.LogError(ex, "Export Endfield gacha log");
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
                InAppToast.MainWindow?.Success($"UID {uid}", $"成功导入 {count} 条终末地寻访记录", 4000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import Endfield gacha log");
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
                Content = $"确定要删除账号「{SelectedAccount.DisplayName}」的所有终末地寻访记录吗？此操作不可撤销。",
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
            _logger.LogError(ex, "Delete Endfield account");
            InAppToast.MainWindow?.Error(ex);
        }
    }

    #endregion
}
