using TrashPanda.Core.Drives;

namespace TrashPanda.Core.Tests;

public class DriveBusTests
{
    [Theory]
    [InlineData(@"\\sunucu\paylasim\TrashPanda.Karantina")]
    [InlineData("")]
    [InlineData("göreli")]
    public void Network_and_unknown_locations_are_not_internal(string path) => Assert.False(DriveBus.IsInternal(path));

    [Fact]
    public void Removable_drives_are_not_internal()
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType != DriveType.Fixed))
            Assert.False(DriveBus.IsInternal(d.Name));
    }
}
