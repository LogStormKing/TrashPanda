using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace TrashPanda.App.Services;

/// <summary>Uygulamanın tek kopya çalışmasını sağlar; ikinci açılış isteğini açık olan pencereye iletir.</summary>
public static class SingleInstance
{
    /// <summary>Yönetici olarak yeniden başlatırken: önceki kopyanın kapanması beklenir.</summary>
    public const string RestartArgument = "--restart";

    /// <summary>Açık kopyayı düzgünce kapatır (kurulum betiği kullanır). Çıkış kodu 0: açık kopya kalmadı.</summary>
    public const string QuitArgument = "--quit";

    private const string MutexName = @"Local\TrashPanda.TekKopya";
    private static readonly string PipeName = $"TrashPanda.TekKopya.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
    private static Mutex? _mutex;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Bu kopya ilk (tek) kopya mı?</summary>
    public static bool TryAcquire(TimeSpan wait)
    {
        try
        {
            _mutex ??= new Mutex(false, MutexName);
            return _mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException) { return true; } // önceki kopya kapandı
        catch (UnauthorizedAccessException) { return false; } // yönetici olarak açık bir kopya var
    }

    /// <summary>Diğer kopyadan gelen istek: kapan ya da pencereyi göster (ve varsa klasörü tara).</summary>
    public readonly record struct Request(bool Quit, string? AnalyzePath);

    /// <summary>Hiçbir yolda bulunamayan bir karakterle başlar.</summary>
    public const string QuitMessage = "|quit";

    public static Request Parse(string? line) =>
        line == QuitMessage ? new(true, null) : new(false, string.IsNullOrEmpty(line) ? null : line);

    /// <summary>Açık kopyaya pencereyi göstermesini (ve varsa klasörü taramasını) söyler. Ulaşılamazsa false.</summary>
    public static bool Notify(string? analyzePath) => Send(analyzePath ?? "");

    /// <summary>Açık kopyadan kapanmasını ister ve bekler. İşlem sürüyorsa açık kopya kullanıcıya sorar.</summary>
    public static bool QuitRunning(TimeSpan wait) => TryAcquire(TimeSpan.Zero) || (Send(QuitMessage) && TryAcquire(wait));

    private static bool Send(string message)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            AllowSetForegroundWindow(-1); // açık pencere öne gelebilsin
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(message);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Diğer kopyalardan gelen istekleri dinler. <paramref name="received"/> arka plan iş parçacığında çağrılır.</summary>
    public static void Listen(Action<Request> received) => _ = Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync();
                using var reader = new StreamReader(pipe);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var line = await reader.ReadLineAsync(timeout.Token);
                received(Parse(line));
            }
            catch
            {
                await Task.Delay(500); // bağlantı yarıda kesildi: yeniden dinle
            }
        }
    });
}
