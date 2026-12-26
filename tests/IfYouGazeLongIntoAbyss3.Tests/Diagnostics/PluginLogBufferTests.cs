using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using IfYouGazeLongIntoAbyss3.Diagnostics;
using Xunit;

namespace IfYouGazeLongIntoAbyss3.Tests.Diagnostics;

public class PluginLogBufferTests
{
    [Fact]
    public void TryParseLevels_SupportsAllAliasesCombinationsAndRejectsInvalidTokens()
    {
        Assert.True(PluginLogLevelExtensions.TryParseLevels(null, out HashSet<PluginLogLevel>? allNull));
        Assert.Null(allNull);

        Assert.True(PluginLogLevelExtensions.TryParseLevels("   ", out HashSet<PluginLogLevel>? allEmpty));
        Assert.Null(allEmpty);

        Assert.True(PluginLogLevelExtensions.TryParseLevels("ALL", out HashSet<PluginLogLevel>? allKeyword));
        Assert.Null(allKeyword);

        Assert.True(PluginLogLevelExtensions.TryParseLevels("info, warning, ERROR", out HashSet<PluginLogLevel>? subset));
        Assert.NotNull(subset);
        Assert.Equal(3, subset!.Count);
        Assert.Contains(PluginLogLevel.Info, subset);
        Assert.Contains(PluginLogLevel.Warn, subset);
        Assert.Contains(PluginLogLevel.Error, subset);

        Assert.True(PluginLogLevelExtensions.TryParseLevels("warn", out HashSet<PluginLogLevel>? warnOnly));
        Assert.Single(warnOnly!);
        Assert.Contains(PluginLogLevel.Warn, warnOnly!);

        Assert.False(PluginLogLevelExtensions.TryParseLevels("info,", out _));
        Assert.False(PluginLogLevelExtensions.TryParseLevels(",warn", out _));
        Assert.False(PluginLogLevelExtensions.TryParseLevels("debug", out _));
        Assert.False(PluginLogLevelExtensions.TryParseLevels("info,fatal", out _));
    }

    [Fact]
    public void AppendQueryAndClear_EnforceCapacityOrderingFilteringAndMonotonicIds()
    {
        var baseTime = new DateTimeOffset(2026, 12, 27, 1, 0, 0, TimeSpan.Zero);
        var buffer = new PluginLogBuffer(capacity: 4, utcNow: () => baseTime);

        Assert.Null(buffer.Append(PluginLogLevel.Info, "   \r\n"));
        buffer.Append(PluginLogLevel.Info, "first line\r\n");
        buffer.Append(PluginLogLevel.Warn, "Automation warning");
        buffer.Append(PluginLogLevel.Error, "Network error");
        buffer.Append(PluginLogLevel.Info, "second line");
        buffer.Append(PluginLogLevel.Warn, "automation retry");

        Assert.Equal(4, buffer.Count);
        Assert.Equal(5, buffer.LatestId);

        PluginLogQueryResult all = buffer.Query();
        Assert.Equal(4, all.Count);
        Assert.Equal(4, all.TotalBuffered);
        Assert.Equal(4, all.Capacity);
        Assert.Equal(5, all.LatestId);
        Assert.Equal(new[] { 2L, 3L, 4L, 5L }, new[] { all.Items[0].Id, all.Items[1].Id, all.Items[2].Id, all.Items[3].Id });
        Assert.Equal("warn", all.Items[0].Level);
        Assert.Equal("error", all.Items[1].Level);

        PluginLogQueryResult warnOrError = buffer.Query(
            levels: new[] { PluginLogLevel.Warn, PluginLogLevel.Error },
            search: "AUTOMATION");
        Assert.Equal(2, warnOrError.Count);
        Assert.Equal(new[] { 2L, 5L }, new[] { warnOrError.Items[0].Id, warnOrError.Items[1].Id });

        PluginLogQueryResult limited = buffer.Query(limit: 2);
        Assert.Equal(new[] { 4L, 5L }, new[] { limited.Items[0].Id, limited.Items[1].Id });

        PluginLogQueryResult after = buffer.Query(afterId: 2, limit: 2);
        Assert.Equal(new[] { 3L, 4L }, new[] { after.Items[0].Id, after.Items[1].Id });

        PluginLogQueryResult cleared = buffer.Clear();
        Assert.Equal(0, cleared.Count);
        Assert.Equal(0, cleared.TotalBuffered);
        Assert.Equal(4, cleared.Capacity);
        Assert.Equal(5, cleared.LatestId);

        PluginLogEntry? next = buffer.Append(PluginLogLevel.Info, "after clear");
        Assert.NotNull(next);
        Assert.Equal(6, next!.Id);
    }

    [Fact]
    public async Task ConcurrentAppendAndQuery_IsThreadSafe()
    {
        var buffer = new PluginLogBuffer(capacity: 200);
        const int writers = 4;
        const int perWriter = 150;

        var tasks = new List<Task>();
        for (int w = 0; w < writers; w++)
        {
            int writerId = w;
            tasks.Add(Task.Run(() =>
            {
                for (int i = 0; i < perWriter; i++)
                {
                    buffer.Append(PluginLogLevel.Info, $"w{writerId}-{i}");
                    if (i % 10 == 0)
                    {
                        _ = buffer.Query(limit: 20);
                    }
                }
            }));
        }

        await Task.WhenAll(tasks);

        Assert.Equal(200, buffer.Count);
        Assert.Equal(writers * perWriter, buffer.LatestId);
        PluginLogQueryResult snapshot = buffer.Query(limit: 200);
        Assert.Equal(200, snapshot.Count);
        for (int i = 1; i < snapshot.Items.Count; i++)
        {
            Assert.True(snapshot.Items[i].Id > snapshot.Items[i - 1].Id);
        }
    }
}
