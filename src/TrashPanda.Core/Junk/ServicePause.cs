using System.Management;

namespace TrashPanda.Core.Junk;

public interface IServiceControl
{
    bool IsRunning(string name);
    /// <summary>Servis gerçekten durana kadar bekler; durmazsa false.</summary>
    bool Stop(string name);
    bool Start(string name);
}

/// <summary>Kullandığı dosyalar temizlenirken Windows servislerini durdurur, bitince yeniden başlatır.</summary>
internal sealed class ServicePause : IDisposable
{
    private readonly IServiceControl _services;
    private readonly Stack<string> _stopped = new();

    /// <summary>Çalışan servislerin hepsi durdu mu? Durmadıysa dosyaları kullanımdadır, silinmemeli.</summary>
    public bool Ready { get; } = true;

    public ServicePause(IReadOnlyList<string> names, IServiceControl services)
    {
        _services = services;
        foreach (var name in names)
        {
            if (!services.IsRunning(name)) continue;
            _stopped.Push(name);
            if (services.Stop(name)) continue;
            Ready = false;
            return;
        }
    }

    public void Dispose()
    {
        while (_stopped.TryPop(out var name)) _services.Start(name);
    }
}

internal sealed class WindowsServices : IServiceControl
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static string State(string name)
    {
        try
        {
            using var service = new ManagementObject($"Win32_Service.Name='{name}'");
            return service["State"] as string ?? "";
        }
        catch (ManagementException) { return "Stopped"; } // servis bu Windows'ta yok
    }

    private static void Invoke(string name, string method)
    {
        using var service = new ManagementObject($"Win32_Service.Name='{name}'");
        service.InvokeMethod(method, null);
    }

    public bool IsRunning(string name) => State(name) != "Stopped";

    public bool Stop(string name)
    {
        try
        {
            Invoke(name, "StopService");
            for (var until = DateTime.UtcNow + Timeout; DateTime.UtcNow < until; Thread.Sleep(250))
                if (State(name) == "Stopped") return true;
        }
        catch { }
        return false;
    }

    public bool Start(string name)
    {
        try
        {
            Invoke(name, "StartService");
            return true;
        }
        catch { return false; }
    }
}
