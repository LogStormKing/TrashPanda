using TrashPanda.Core.Localization;

namespace TrashPanda.App.Services;

/// <summary>Şu an dosyalara dokunan işlemler (silme, temizlik, geri yükleme, sıkıştırma). Sürerken uygulama sormadan kapanmaz.</summary>
public static class RunningOperations
{
    private static readonly Lock Gate = new();
    private static readonly List<Operation> Running = [];
    private static bool _asking;

    /// <summary>En son başlayan işlemin adı; yoksa null.</summary>
    public static string? Current
    {
        get { lock (Gate) return Running.LastOrDefault()?.Name; }
    }

    /// <summary>Dönen nesne kapatılınca işlem bitmiş sayılır.</summary>
    public static IDisposable Begin(string name)
    {
        var operation = new Operation(name);
        lock (Gate) Running.Add(operation);
        return operation;
    }

    /// <summary>Uygulama kapanabilir mi? Süren işlem varsa kullanıcıya sorar.</summary>
    public static async Task<bool> MayExitAsync(IDialogs dialogs)
    {
        if (Current is not { } name) return true;
        if (_asking) return false; // soru zaten ekranda
        _asking = true;
        try
        {
            return await dialogs.ConfirmAsync(Loc.T("Bir işlem sürüyor"),
                Loc.F("{0}\n\nŞimdi kapatırsanız işlem yarıda kalır.", name), Loc.T("Yine de kapat"), danger: true);
        }
        finally { _asking = false; }
    }

    private sealed class Operation(string name) : IDisposable
    {
        public string Name { get; } = name;
        public void Dispose() { lock (Gate) Running.Remove(this); }
    }
}
