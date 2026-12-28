using IntegratedModManager.Core.Repository;

namespace IntegratedModManager.Core.Tests;

public sealed class RepositoryRefreshTests
{
    private sealed class Entry(string path, string state) { public string Path { get; } = path; public string State { get; set; } = state; }

    [Fact]
    public void WhatIsStillThereStaysTheSameObject()
    {
        Entry coat = new("A/Coat", "off"), hat = new("A/Hat", "off"), gone = new("A/Gone", "off");
        Entry newCoat = new("A/Coat", "on"), dress = new("A/Dress", "off"), renamed = new("A/hat", "off");
        List<Entry> result = RepositoryRefresh.Keep([gone, hat, coat], [newCoat, dress, renamed], entry => entry.Path, (kept, found) => kept.State = found.State);
        Assert.Equal([coat, dress, renamed], result);
        Assert.Equal("on", coat.State);
        Assert.Equal(["x"], RepositoryRefresh.Keep([], ["x"], value => value, (_, _) => { }));
    }
}
