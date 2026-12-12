using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hozine.Core.Models;

namespace Hozine.Desktop.ViewModels;

public partial class AccountsViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private CancellationTokenSource? _loginCts;

    public ObservableCollection<Account> Accounts { get; } = new();

    [ObservableProperty] private Account? _selectedAccount;
    [ObservableProperty] private string _offlineName = "";
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private bool _loginPanelVisible;
    [ObservableProperty] private string _deviceCodeText = "";
    [ObservableProperty] private string _verificationUri = "";
    [ObservableProperty] private string _loginStatus = "";
    [ObservableProperty] private bool _hasAccounts;

    public AccountsViewModel(MainWindowViewModel shell) => _shell = shell;

    public void Refresh()
    {
        Accounts.Clear();
        foreach (var account in _shell.Service.Config.Accounts) Accounts.Add(account);
        HasAccounts = Accounts.Count > 0;

        var selectedId = _shell.Service.Config.Settings.SelectedAccountId;
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == selectedId) ?? Accounts.FirstOrDefault();
    }

    partial void OnSelectedAccountChanged(Account? value)
    {
        if (value == null) return;
        _shell.Service.Config.Settings.SelectedAccountId = value.Id;
        _shell.Service.Config.SaveSettings();
        _shell.RefreshAccountChip();
    }

    [RelayCommand]
    private void AddOffline()
    {
        try
        {
            var account = _shell.Service.AddOfflineAccount(OfflineName);
            OfflineName = "";
            Refresh();
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == account.Id);
            _shell.Notify($"已添加离线账户 {account.Name}");
        }
        catch (Exception ex)
        {
            _shell.Notify(ex.Message, true);
        }
    }

    [RelayCommand]
    private void RemoveAccount(Account? account)
    {
        account ??= SelectedAccount;
        if (account == null) return;
        _shell.Service.RemoveAccount(account);
        Refresh();
        _shell.Notify($"已移除 {account.Name}");
    }

    [RelayCommand]
    private void SelectAccount(Account? account)
    {
        if (account == null) return;
        SelectedAccount = account;
        _shell.Notify($"当前账户：{account.Name}");
    }

    [RelayCommand]
    private void CancelLogin()
    {
        _loginCts?.Cancel();
        IsLoggingIn = false;
        LoginPanelVisible = false;
        LoginStatus = "";
    }

    [RelayCommand]
    private async Task MicrosoftLogin()
    {
        if (IsLoggingIn) return;
        IsLoggingIn = true;
        LoginPanelVisible = true;
        LoginStatus = "正在向微软申请设备码…";
        DeviceCodeText = "";

        _loginCts = new CancellationTokenSource();
        var ct = _loginCts.Token;
        try
        {
            var code = await _shell.Service.Microsoft.RequestDeviceCodeAsync(ct);
            DeviceCodeText = code.UserCode;
            VerificationUri = code.VerificationUri;
            LoginStatus = "请打开下面的网址，输入代码并登录你的微软账户";
            try
            {
                Process.Start(new ProcessStartInfo(code.VerificationUri) { UseShellExecute = true });
            }
            catch { }

            var account = await _shell.Service.Microsoft.WaitForLoginAsync(code, status =>
            {
                Dispatcher.UIThread.Post(() => LoginStatus = status);
            }, ct);

            var existing = _shell.Service.Config.Accounts.FirstOrDefault(a => a.Uuid == account.Uuid);
            if (existing != null)
            {
                var idx = _shell.Service.Config.Accounts.IndexOf(existing);
                account.Id = existing.Id;
                _shell.Service.Config.Accounts[idx] = account;
            }
            else
            {
                _shell.Service.Config.Accounts.Add(account);
            }

            _shell.Service.Config.Settings.SelectedAccountId = account.Id;
            _shell.Service.Config.SaveAccounts();
            _shell.Service.Config.SaveSettings();

            Refresh();
            _shell.RefreshAccountChip();
            LoginStatus = $"登录成功：{account.Name}";
            _shell.Notify($"微软账户 {account.Name} 登录成功");
            await Task.Delay(1200);
            LoginPanelVisible = false;
        }
        catch (OperationCanceledException)
        {
            LoginStatus = "已取消";
        }
        catch (Exception ex)
        {
            LoginStatus = "登录失败：" + ex.Message;
            _shell.Notify(ex.Message, true);
        }
        finally
        {
            IsLoggingIn = false;
        }
    }

    [RelayCommand]
    private void OpenVerification()
    {
        if (string.IsNullOrWhiteSpace(VerificationUri)) return;
        try
        {
            Process.Start(new ProcessStartInfo(VerificationUri) { UseShellExecute = true });
        }
        catch { }
    }
}
