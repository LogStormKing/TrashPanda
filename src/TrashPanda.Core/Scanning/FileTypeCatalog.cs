using TrashPanda.Core.Localization;
namespace TrashPanda.Core.Scanning;

/// <summary>Dosya uzantılarını anlaşılır gruplara ayırır (Video, Oyun, Arşiv...).</summary>
public static class FileTypeCatalog
{
    private static readonly Dictionary<string, string> Map = Build();

    private static Dictionary<string, string> Build()
    {
        var groups = new (string Category, string Extensions)[]
        {
            ("Video", ".mp4 .mkv .avi .mov .wmv .flv .webm .m4v .mpg .mpeg .ts .m2ts .3gp"),
            (Loc.T("Ses"), ".mp3 .wav .flac .aac .ogg .wma .m4a .opus .aiff"),
            (Loc.T("Resim"), ".jpg .jpeg .png .gif .bmp .tif .tiff .webp .heic .raw .cr2 .nef .arw .dng .psd .svg .ico"),
            (Loc.T("Belge"), ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .rtf .odt .ods .odp .epub .md .csv"),
            (Loc.T("Arşiv"), ".zip .rar .7z .tar .gz .bz2 .xz .zst .cab .tgz"),
            (Loc.T("Disk imajı"), ".iso .img .vhd .vhdx .vmdk .vdi .wim .esd .qcow2"),
            (Loc.T("Program / Kurulum"), ".exe .msi .msix .appx .appxbundle .msixbundle .dll .sys .ocx"),
            (Loc.T("Oyun verisi"), ".pak .vpk .bsa .ba2 .forge .bundle .assets .resource .ress .resS .upk .uasset .uexp .ubulk .ucas .utoc .big .bin .dat .arc .rpf .cpk .gcf .starpak .rpak .mbin .sga .wad .bnk .pck .wem .001 .002 .003 .004 .005"),
            (Loc.T("Yapay zeka modeli"), ".safetensors .gguf .ckpt .pt .pth .onnx .h5 .keras .tflite .pb .mlmodel"),
            (Loc.T("Veri / Kayıt"), ".bag .db3 .mcap .parquet .feather .hdf5 .hdf .npy .npz .pkl .pickle .tfrecord .mat .las .laz .pcd .ply"),
            (Loc.T("Geliştirme"), ".cs .js .ts .tsx .jsx .py .java .cpp .c .h .hpp .go .rs .json .xml .yml .yaml .pdb .obj .lib .a .o .class .jar .nupkg .whl .ipynb"),
            (Loc.T("Veritabanı"), ".db .sqlite .sqlite3 .mdf .ldf .accdb .mdb .edb .sdf"),
            (Loc.T("Önbellek / Geçici"), ".tmp .temp .cache .bak .old .dmp .etl .log .crdownload .part"),
            (Loc.T("Sanal makine / Sistem"), ".avhdx .vmsn .vmem .vsv .bin"),
        };

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (category, exts) in groups)
            foreach (var ext in exts.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                map.TryAdd(ext, category);
        return map;
    }

    public static string GetCategory(string extension)
    {
        if (string.IsNullOrEmpty(extension)) return Loc.T("Uzantısız");
        return Map.TryGetValue(extension, out var c) ? c : Loc.T("Diğer");
    }

    /// <summary>Uzantı istatistiklerini kategori bazında toplar.</summary>
    public static IReadOnlyList<FileTypeStat> Summarize(IEnumerable<ExtensionStat> extensions)
    {
        var result = new Dictionary<string, FileTypeStat>();
        foreach (var ext in extensions)
        {
            var cat = GetCategory(ext.Extension);
            if (!result.TryGetValue(cat, out var stat))
                result[cat] = stat = new FileTypeStat { Category = cat };
            stat.Bytes += ext.Bytes;
            stat.Count += ext.Count;
            stat.TopExtensions.Add(ext);
        }

        foreach (var s in result.Values)
        {
            var top = s.TopExtensions.OrderByDescending(e => e.Bytes).Take(5).ToList();
            s.TopExtensions.Clear();
            s.TopExtensions.AddRange(top);
        }

        return result.Values.OrderByDescending(s => s.Bytes).ToList();
    }

    /// <summary>Birden fazla sürücünün uzantı listelerini birleştirir.</summary>
    public static IReadOnlyList<ExtensionStat> Merge(IEnumerable<IEnumerable<ExtensionStat>> lists)
    {
        var merged = new Dictionary<string, ExtensionStat>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in lists)
            foreach (var e in list)
            {
                if (!merged.TryGetValue(e.Extension, out var s))
                    merged[e.Extension] = s = new ExtensionStat { Extension = e.Extension };
                s.Bytes += e.Bytes;
                s.Count += e.Count;
            }
        return merged.Values.OrderByDescending(s => s.Bytes).ToList();
    }
}
