using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Wisp.Services;

/// <summary>In-window modal dialogs and toasts (rendered by MainWindow), so the app never shows stock message boxes.</summary>
public sealed partial class DialogService : ObservableObject
{
    public static DialogService Instance { get; } = new();

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _inputText = "";
    [ObservableProperty] private bool _hasInput;
    [ObservableProperty] private string _confirmText = "OK";
    [ObservableProperty] private string _cancelText = "Cancel";
    [ObservableProperty] private bool _isDestructive;

    [ObservableProperty] private string? _toast;
    private TaskCompletionSource<string?>? _pending;
    private CancellationTokenSource? _toastCts;

    public Task<string?> Prompt(string title, string message, string initial, string confirm = "Save")
    {
        Title = title; Message = message; InputText = initial; HasInput = true;
        ConfirmText = confirm; CancelText = "Cancel"; IsDestructive = false;
        return Open();
    }

    public async Task<bool> Confirm(string title, string message, string confirm, bool destructive = false)
    {
        Title = title; Message = message; HasInput = false; InputText = "";
        ConfirmText = confirm; CancelText = "Cancel"; IsDestructive = destructive;
        return await Open() != null;
    }

    private Task<string?> Open()
    {
        _pending?.TrySetResult(null);
        _pending = new TaskCompletionSource<string?>();
        IsOpen = true;
        return _pending.Task;
    }

    [RelayCommand]
    private void Accept()
    {
        if (HasInput && string.IsNullOrWhiteSpace(InputText)) return;
        IsOpen = false;
        _pending?.TrySetResult(HasInput ? InputText.Trim() : "ok");
    }

    [RelayCommand]
    private void Cancel()
    {
        IsOpen = false;
        _pending?.TrySetResult(null);
    }

    public async void ShowToast(string text)
    {
        _toastCts?.Cancel();
        var cts = _toastCts = new CancellationTokenSource();
        Toast = text;
        try { await Task.Delay(2600, cts.Token); } catch (TaskCanceledException) { return; }
        if (!cts.IsCancellationRequested) Toast = null;
    }
}
