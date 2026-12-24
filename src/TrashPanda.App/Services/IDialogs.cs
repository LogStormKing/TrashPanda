namespace TrashPanda.App.Services;

/// <summary>Kullanıcıya soru soran ya da bilgi veren pencereler.</summary>
public interface IDialogs
{
    /// <summary>Evet/Hayır onayı. Evet seçilirse true.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false);
    Task InfoAsync(string title, string message);
}

/// <summary>Gerçek mesaj kutuları.</summary>
public sealed class WindowDialogs : IDialogs
{
    public static readonly IDialogs Instance = new WindowDialogs();

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false) =>
        Dialogs.ConfirmAsync(title, message, confirmText, danger);

    public Task InfoAsync(string title, string message) => Dialogs.InfoAsync(title, message);
}
