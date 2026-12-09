using System.Text.Json;
using Dumpcito.Core.Work;
using Xunit;

namespace Dumpcito.Core.Tests;

public class TodayTests
{
    public static IEnumerable<object[]> Cases() =>
        SpecDir.Load("today-cases.json").GetProperty("cases").EnumerateArray().Select(c => new object[] { c.GetProperty("name").GetString()! });

    static JsonElement Case(string name) =>
        SpecDir.Load("today-cases.json").GetProperty("cases").EnumerateArray().First(c => c.GetProperty("name").GetString() == name);

    static string S(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    [Fact]
    public void SpecHasCases() => Assert.True(Cases().Count() >= 8);

    [Theory, MemberData(nameof(Cases))]
    public void MatchesSpec(string name)
    {
        var c = Case(name);
        var meetings = c.GetProperty("meetings").EnumerateArray().Select(m => new WorkMeeting
        { Id = S(m, "id"), Title = S(m, "title"), Start = S(m, "start"), End = S(m, "end"), JoinUrl = S(m, "joinUrl") }).ToList();
        var items = c.GetProperty("items").EnumerateArray().Select(i => new WorkItem { Id = S(i, "id"), Urgency = S(i, "urgency"), At = S(i, "at") }).ToList();
        var preps = c.GetProperty("preps").EnumerateArray().Select(p => p.GetString()!).ToHashSet();
        var brief = c.TryGetProperty("brief", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        var now = DateTimeOffset.Parse(S(c, "now"), System.Globalization.CultureInfo.InvariantCulture);

        var got = TodayLogic.Summarize(meetings, items, preps, brief, now);
        var exp = c.GetProperty("expected");

        Assert.Equal(S(exp, "header"), got.Header);
        Assert.Equal(exp.GetProperty("meetingsToday").GetInt32(), got.MeetingsToday);
        Assert.Equal(exp.GetProperty("needYou").GetInt32(), got.NeedYou);
        Assert.Equal(exp.GetProperty("empty").GetBoolean(), got.Empty);
        Assert.Equal(exp.GetProperty("top").EnumerateArray().Select(x => x.GetString()), got.TopIds);
        Assert.Equal(exp.GetProperty("more").GetInt32(), got.More);
        Assert.Equal(S(exp, "briefLine"), got.BriefLine);
        var next = exp.GetProperty("next");
        if (next.ValueKind == JsonValueKind.Null) Assert.Null(got.Next);
        else
        {
            Assert.NotNull(got.Next);
            Assert.Equal(S(next, "id"), got.Next!.Meeting.Id);
            Assert.Equal(next.GetProperty("minutes").GetInt32(), got.Next.Minutes);
            Assert.Equal(S(next, "until"), got.Next.Until);
            Assert.Equal(next.GetProperty("join").GetBoolean(), got.Next.CanJoin);
            Assert.Equal(next.GetProperty("prep").GetBoolean(), got.Next.HasPrep);
        }
    }
}
