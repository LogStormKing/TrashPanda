namespace TrashPanda.Core.Quarantine;

/// <summary>Sürücülerdeki karantinalar. USB disk sonradan takılıp çıkarılabildiği için liste yenilenebilir.</summary>
/// <param name="probe">Sürücülerdeki karantina klasörleri; sürücü zamanında yanıt vermediyse Exists null.</param>
internal sealed class VaultRegistry(string profileRoot, Func<string, bool> autoDeletes, Func<IReadOnlyList<(string Root, bool? Exists)>> probe)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, QuarantineVault> _vaults = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _loaded;

    public QuarantineVault For(string root)
    {
        lock (_gate)
        {
            if (!_vaults.TryGetValue(root, out var vault))
                _vaults[root] = vault = new QuarantineVault(root, autoDeletes(root));
            return vault;
        }
    }

    public IReadOnlyList<QuarantineVault> All()
    {
        if (!_loaded) Refresh();
        lock (_gate) return [.. _vaults.Values];
    }

    /// <summary>Yeni takılan sürücülerdeki karantinaları ekler, çıkarılanları listeden kaldırır (dosyalarına dokunmaz).</summary>
    public void Refresh()
    {
        var found = probe(); // yavaş olabilir: kilit dışında
        lock (_gate)
        {
            For(profileRoot);
            foreach (var (root, exists) in found)
            {
                if (exists == true) For(root);
                else if (exists == false) _vaults.Remove(root);
            }

            // Sürücü harfi artık yoksa. Harfi olmayan ağ yolları (\\sunucu\paylaşım) sürücü listesinde zaten görünmez.
            var known = found.Select(f => f.Root).Append(profileRoot).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var root in _vaults.Keys.Where(r => !known.Contains(r) && !r.StartsWith(@"\\")).ToList()) _vaults.Remove(root);
            _loaded = true;
        }
    }
}
