using System.Buffers.Binary;
using System.Text;
using TrashPanda.Core.Drives;
using TrashPanda.Core.Scanning;

namespace TrashPanda.Core.Tests;

/// <summary>Hızlı tarama gerçek diskte yönetici yetkisi ister; burada elle yazılmış MFT kayıtlarıyla denenir.</summary>
[Collection("Global state")]
public class MftTests
{
    private const int RecordSize = 1024;
    private const uint StandardInformation = 0x10, FileName = 0x30, Data = 0x80;
    private const uint CloudOnly = 0x400000;

    // ------------------------------------------------------------------ Kayıt yazma

    private static byte[] Attribute(uint type, byte[] value, string name = "")
    {
        var header = 0x18 + name.Length * 2;
        var a = new byte[(header + value.Length + 7) / 8 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(a, type);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(4), a.Length);
        a[9] = (byte)name.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x0A), 0x18);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(0x10), value.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x14), (ushort)header);
        Encoding.Unicode.GetBytes(name).CopyTo(a, 0x18);
        value.CopyTo(a, header);
        return a;
    }

    /// <summary>İçeriği MFT'nin dışında duran dosya: yalnızca boyutu ve parçaları yazılır.</summary>
    private static byte[] NonResident(long size, byte[]? runs = null, long firstCluster = 0)
    {
        runs ??= [0];
        var a = new byte[(0x40 + runs.Length + 7) / 8 * 8];
        BinaryPrimitives.WriteUInt32LittleEndian(a, Data);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(4), a.Length);
        a[8] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x10), firstCluster);
        BinaryPrimitives.WriteUInt16LittleEndian(a.AsSpan(0x20), 0x40);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(0x30), size);
        runs.CopyTo(a, 0x40);
        return a;
    }

    private static byte[] Name(long parent, string name, byte space = 1)
    {
        var v = new byte[0x42 + name.Length * 2];
        BinaryPrimitives.WriteInt64LittleEndian(v, parent | 7L << 48); // üst 16 bit sıra numarasıdır, yok sayılmalı
        v[0x40] = (byte)name.Length;
        v[0x41] = space;
        Encoding.Unicode.GetBytes(name).CopyTo(v, 0x42);
        return Attribute(FileName, v);
    }

    private static byte[] Info(DateTime written, uint attributes = 0)
    {
        var v = new byte[0x30];
        BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(8), written.ToFileTime());
        BinaryPrimitives.WriteUInt32LittleEndian(v.AsSpan(0x20), attributes);
        return Attribute(StandardInformation, v);
    }

    private static byte[] Record(bool directory, long baseRecord, params byte[][] attributes)
    {
        var r = new byte[RecordSize];
        "FILE"u8.CopyTo(r);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), 0x30); // düzeltme dizisi
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x14), 0x38);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x16), (ushort)(directory ? 3 : 1));
        BinaryPrimitives.WriteInt64LittleEndian(r.AsSpan(0x20), baseRecord);
        var offset = 0x38;
        foreach (var a in attributes) { a.CopyTo(r, offset); offset += a.Length; }
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(offset), 0xFFFFFFFF);
        BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(0x18), offset + 8);

        // Windows her 512 baytın son iki baytını sıra numarasıyla değiştirip aslını düzeltme dizisinde saklar.
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x30), 0xABCD);
        for (var i = 1; i <= 2; i++)
        {
            r.AsSpan(i * 512 - 2, 2).CopyTo(r.AsSpan(0x30 + 2 * i));
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(i * 512 - 2), 0xABCD);
        }
        return r;
    }

    private static readonly DateTime Written = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
    private static readonly DriveSummary Drive = new(@"C:\", "", "NTFS", DriveType.Fixed, 1000, 0);

    private static ScanResult Scan(params (int Index, byte[] Record)[] records)
    {
        var all = new byte[records.Max(r => r.Index) + 1][];
        foreach (var (index, record) in records) all[index] = record;
        return MftScanner.FromRecords(Drive, all.Select(r => r ?? new byte[RecordSize]).ToList(), topFileCount: 10);
    }

    private static (int, byte[]) Root => (5, Record(true, 0, Name(5, ".")));

    // ------------------------------------------------------------------ Testler

    [Fact]
    public void Tree_and_sizes_are_read_from_the_records()
    {
        var r = Scan(Root,
            (30, Record(true, 0, Info(Written), Name(5, "Belgeler"))),
            (31, Record(true, 0, Info(Written), Name(30, "Eski"))),
            (32, Record(false, 0, Info(Written), Name(31, "ödev.docx"), NonResident(5000))),
            (33, Record(false, 0, Info(Written), Name(30, "not.txt"), Attribute(Data, new byte[70]))));

        Assert.Equal(5070, r.Root.Size);
        Assert.Equal((2, 2), (r.Root.FileCount, r.Root.FolderCount));
        Assert.Equal(5000, r.Root.Find(@"C:\Belgeler\Eski")!.Size);
        Assert.Equal(70, r.Root.Find(@"C:\Belgeler")!.DirectFileBytes);
        Assert.Equal(new FileEntry(@"C:\Belgeler\Eski\ödev.docx", 5000, Written), r.LargestFiles[0]);
        Assert.Equal(5000, r.Extensions.Single(e => e.Extension == ".docx").Bytes);
    }

    [Fact]
    public void Long_name_is_used_instead_of_the_short_one() =>
        Assert.Equal(@"C:\uzun dosya adı.txt", Scan(Root,
            (30, Record(false, 0, Name(5, "UZUNDO~1.TXT", space: 2), Name(5, "uzun dosya adı.txt"), Attribute(Data, new byte[10])))).LargestFiles[0].FullPath);

    [Fact]
    public void File_with_two_names_is_counted_once() =>
        Assert.Equal(5000, Scan(Root,
            (30, Record(false, 0, Name(5, "a.bin"), Name(5, "b.bin"), NonResident(5000)))).Root.Size);

    [Fact]
    public void Only_the_content_counts_not_the_alternate_streams() =>
        Assert.Equal(10, Scan(Root,
            (30, Record(false, 0, Name(5, "a.exe"), Attribute(Data, new byte[10]), Attribute(Data, new byte[200], "Zone.Identifier")))).Root.Size);

    [Fact]
    public void Size_in_an_extension_record_belongs_to_the_file()
    {
        // Çok parçalı dosyada öznitelikler başka kayıtlara taşar; yalnızca ilk parça boyutu taşır.
        var r = Scan(Root,
            (30, Record(false, 0, Name(5, "büyük.iso"))),
            (31, Record(false, 30, NonResident(9000))),
            (32, Record(false, 30, NonResident(0, firstCluster: 50))));
        Assert.Equal(9000, r.Root.Size);
        Assert.Equal(1, r.Root.FileCount);
    }

    [Fact]
    public void Deleted_and_half_written_records_are_ignored()
    {
        var deleted = Record(false, 0, Name(5, "silinmiş.bin"), NonResident(5000));
        deleted[0x16] = 0;
        var torn = Record(false, 0, Name(5, "yarım.bin"), NonResident(5000));
        torn[1022] ^= 0xFF;
        Assert.Equal(0, Scan(Root, (30, deleted), (31, torn), (32, Record(false, 0, Name(5, "boş.txt"), Attribute(Data, [])))).Root.Size);
    }

    [Fact]
    public void Files_only_in_the_cloud_do_not_take_space()
    {
        var r = Scan(Root, (30, Record(false, 0, Info(Written, CloudOnly), Name(5, "foto.jpg"), NonResident(5000))));
        Assert.Equal((0, 5000), (r.Root.Size, r.Root.CloudOnlyBytes));
    }

    [Fact]
    public void Excluded_folders_are_left_out()
    {
        try
        {
            ScanExclusions.Set([@"C:\Özel"]);
            var r = Scan(Root,
                (30, Record(true, 0, Name(5, "Özel"))),
                (31, Record(false, 0, Name(30, "a.bin"), NonResident(5000))),
                (32, Record(false, 0, Name(5, "b.bin"), NonResident(10))));
            Assert.Equal(10, r.Root.Size);
            Assert.Null(r.Root.Find(@"C:\Özel"));
        }
        finally { ScanExclusions.Set([]); }
    }

    [Fact]
    public void Folders_that_contain_each_other_do_not_hang_the_scan() =>
        Assert.Equal(0, Scan(Root, (30, Record(true, 0, Name(31, "a"))), (31, Record(true, 0, Name(30, "b")))).Root.FolderCount);

    [Fact]
    public void Broken_root_is_reported() =>
        Assert.Throws<InvalidDataException>(() => Scan((5, new byte[RecordSize]), (6, new byte[RecordSize])));

    [Fact]
    public void Pieces_of_the_table_are_found_even_when_they_go_backwards()
    {
        // 0x21: 1 bayt uzunluk, 2 bayt konum. İkinci parça ilkinden 256 küme geride: konum farkı eksi olabilir.
        var record = Record(false, 0, NonResident(0, runs: [0x21, 0x10, 0x00, 0x10, 0x21, 0x08, 0x00, 0xFF, 0x00]));
        Assert.Equal([(0x1000L, 0x10L), (0x0F00L, 0x08L)], MftScanner.ExtentsOf(record));
    }
}
