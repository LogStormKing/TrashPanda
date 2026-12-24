using TrashPanda.Core.Junk;
using TrashPanda.Core.Knowledge;
using TrashPanda.Core.Localization;
using TrashPanda.Core.Quarantine;
using TrashPanda.Core.Scanning;
using TrashPanda.Core.Util;

namespace TrashPanda.App.ViewModels;

/// <summary>Tek bir dosya ya da klasör silinmeden önce gösterilen onay.</summary>
public sealed record DeletePrompt(string Message, bool Danger)
{
    public static DeletePrompt For(string path, long size, bool isDirectory, DeleteMode mode)
    {
        var name = Path.GetFileName(path);
        var kind = isDirectory ? Loc.T("klasörü") : Loc.T("dosyası");
        var bytes = SizeFormatter.Format(size);
        var message = mode switch
        {
            DeleteMode.Quarantine => Loc.F("\"{0}\" {1} ({2}) karantinaya alınacak.\n\n{3}\n\n", name, kind, bytes, path) +
                                     (QuarantineStore.AutoDeletesFor(path)
                                         ? Loc.F("{0} gün boyunca 'Karantina' sekmesinden geri yüklenebilir; sonra otomatik silinir.", QuarantineStore.RetentionDays)
                                         : Loc.T("'Karantina' sekmesinden geri yüklenebilir. Bu sürücüdeki öğeler otomatik silinmez.")),
            DeleteMode.RecycleBin => Loc.F("\"{0}\" {1} ({2}) Geri Dönüşüm Kutusu'na gönderilecek.\n\n{3}\n\nNot: Çöp Kutusu boşaltılana kadar disk alanı açılmaz.", name, kind, bytes, path),
            _ => Loc.F("\"{0}\" {1} ({2}) KALICI olarak silinecek. Bu işlem geri alınamaz.\n\n{3}", name, kind, bytes, path),
        };

        // "Elle silmeyin" denen öğelerde (ör. .git, Steam oyunları) neden silinmemesi gerektiği onayda da yazılır.
        var keep = KnownItems.DescribeKeep(path, isDirectory);
        if (keep is not null)
            message += $"\n\n⚠ {keep.VerdictText}: {keep.Title}. {keep.Description} {keep.Advice}".TrimEnd();

        var excluded = isDirectory ? ScanExclusions.ExcludedInside(path) : null;
        if (excluded is not null)
            message += "\n\n⚠ " + Loc.F("İçinde, taramada hariç tuttuğunuz bir klasör var; o da silinir ve gösterilen boyuta dahil değildir: {0}", excluded);

        return new DeletePrompt(message, keep is not null || excluded is not null || mode == DeleteMode.Permanent);
    }
}
