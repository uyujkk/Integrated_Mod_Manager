using IntegratedModManager.Core.Eff;

namespace IntegratedModManager.Core.Tests.Eff;

public sealed class EffPerformanceTests
{
    [Fact]
    public void TheFiguresComeFromTheLogAndTheNewestReport()
    {
        string root = Directory.CreateTempSubdirectory("imm-perf-").FullName;
        try
        {
            string anchor = Path.Combine(root, "eff.ini"), log = EffReload.LogBeside(anchor);
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            Assert.Empty(EffPerformance.Read(anchor).Samples);
            File.WriteAllText(log, "[02:50:25.100] [pid=1 tid=2] [EFF-FRAME-PERF] frame=9 modsHidden=1 frames=3000 avgFps=100.0 p95Ms=12.40 p99Ms=15.18 maxMs=35.09 effMs=0.050 (x=1) bound=1054 lazy=855\n"
                + "[02:50:30.000] [pid=1 tid=2] [EFF-OTHER] avgFps=1\n[02:50:55.954] [pid=1 tid=2] [EFF-FRAME-PERF] frame=10 modsHidden=0 avgFps=102.2 p95Ms=12.40 effMs=0.043 bound=7\n[02:51:");
            string folder = Path.GetDirectoryName(log)!;
            File.WriteAllText(Path.Combine(folder, "eff_perf_report_20261227_100000.json"), "{}");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "eff_perf_report_20261227_100000.json"), DateTime.UtcNow.AddDays(-1));
            File.WriteAllText(Path.Combine(folder, "eff_perf_report_20261228_100000.json"), """{"verdict":{"headlineZh":"流畅","headlineEn":"Smooth"},"metrics":{"ramWorkingSetMb":6000,"vramAvailable":true,"vramUsedMb":8000,"vramBudgetMb":15000},"mods":[{"id":"a","label":"Small","estimatedVramBytes":5},{"id":"b","estimatedVramBytes":9,"activeInScene":true}]}""");

            EffPerformance read = EffPerformance.Read(anchor);
            Assert.Equal([100.0, 102.2], read.Samples.Select(sample => sample.Fps));
            Assert.True(read.Samples[0].ModsHidden);
            Assert.Equal(.005, read.Samples[0].EffShare, 6);
            Assert.Equal(7, read.Samples[1].Parts);
            Assert.Equal(("流畅", 8000.0, 6000.0), (read.Report!.HeadlineZh, read.Report.VideoMemoryMb, read.Report.MemoryMb));
            Assert.Equal(["b", "Small"], read.Report.Mods.Select(mod => mod.Name));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("02:50:55", "02:51:40", true)]
    [InlineData("02:50:55", "02:53:00", false)]
    [InlineData("23:59:50", "00:00:20", true)]
    public void ASampleIsFreshForALittleOverAMinute(string at, string now, bool fresh)
        => Assert.Equal(fresh, new EffFrameSample(TimeSpan.Parse(at), 60, 0, 0, 0, 0, false, 0).IsFresh(TimeSpan.Parse(now)));

    [Fact]
    public void ABrokenReportIsNone()
    {
        Assert.Null(EffPerformanceReport.Parse("{\"metrics\":", default));
        Assert.Null(EffPerformanceReport.Parse("{}", default));
    }
}
