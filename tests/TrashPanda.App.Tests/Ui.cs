using System.Windows.Threading;
using TrashPanda.App.Services;
using TrashPanda.Core.Quarantine;

// Dil, silme günlüğü ve süren işlemler statik durumdur; testler sırayla çalışır.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TrashPanda.App.Tests;

/// <summary>Testi, uygulamadaki gibi tek bir arayüz iş parçacığında çalıştırır.</summary>
internal static class Ui
{
    public static void Run(Func<Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var frame = new DispatcherFrame();
            async void Start()
            {
                try { await test(); }
                catch (Exception ex) { error = ex; }
                finally { frame.Continue = false; }
            }
            Dispatcher.CurrentDispatcher.BeginInvoke(Start);
            Dispatcher.PushFrame(frame);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "test takıldı");
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition(), "beklenen durum oluşmadı");
    }
}

/// <summary>Sorulanları kaydeder ve verilen yanıtı döndürür.</summary>
internal sealed class FakeDialogs(bool answer = true) : IDialogs
{
    public List<string> Asked { get; } = [];
    public List<string> Shown { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = false)
    {
        Asked.Add(message);
        return Task.FromResult(answer);
    }

    public Task InfoAsync(string title, string message)
    {
        Shown.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>Geçici klasördeki gerçek bir karantina; bilgisayardaki karantinaya dokunulmaz.</summary>
internal sealed class TestQuarantine(string root) : IQuarantine
{
    public QuarantineVault Vault { get; private set; } = new(root, autoDelete: true);
    public List<int> PurgedWith { get; } = [];
    public int Refreshes { get; private set; }

    public IReadOnlyList<QuarantineEntry> GetAll() => Vault.GetAll();
    public void RefreshDrives() => Refreshes++;
    public long PurgeExpired(int retentionDays) { PurgedWith.Add(retentionDays); return 0; }
    public string? Restore(QuarantineEntry entry) => Vault.Restore(entry);
    public (long Freed, int Failed) Purge(IReadOnlyList<QuarantineEntry> entries) => (0, entries.Count(e => !Vault.Purge(e)));
}
