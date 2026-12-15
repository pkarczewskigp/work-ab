using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    private const int Wisla = 1;
    private const int Odra = 2;
    private const int Warta = 3;
    private const int Narew = 4;
    private const int Pilica = 5;
    private const int Tejo = 7;
    private const int Douro = 8;
    private const int Sado = 9;

    private ApiFactory app = null!;
    private HttpClient client = null!;

    [SetUp]
    public async Task SetUp()
    {
        app = new ApiFactory();
        client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        app.Clock.AdjustTime(Utc("2026-11-23T05:30:00Z"));
        await using var connection = app.Services.GetRequiredService<Db>().Open();
        await connection.ExecuteAsync("DELETE FROM bookings");
    }

    [TearDown]
    public void TearDown()
    {
        client.Dispose();
        app.Dispose();
    }

    [Test]
    public async Task Each_office_counts_confirmed_bookings_starting_in_its_own_week()
    {
        await AddBooking(Wisla, "2026-11-23T05:00:00Z");
        await AddBooking(Wisla, "2026-11-26T10:00:00Z");
        await AddBooking(Wisla, "2026-11-23T04:30:00Z");
        await AddBooking(Odra, "2026-11-30T04:59:59Z");
        await AddBooking(Odra, "2026-11-30T05:00:00Z");
        await AddBooking(Odra, "2026-11-25T10:00:00Z", "cancelled");
        await AddBooking(Warta, "2026-11-25T10:00:00Z", "cancelled");
        await AddBooking(Tejo, "2026-11-16T06:00:00Z");
        await AddBooking(Tejo, "2026-11-19T10:00:00Z");
        await AddBooking(Tejo, "2026-11-23T05:00:00Z");
        await AddBooking(Tejo, "2026-11-16T05:30:00Z");
        await AddBooking(Douro, "2026-11-23T06:00:00Z");
        await AddBooking(Sado, "2026-11-23T05:59:59Z");
        await AddBooking(Sado, "2026-11-18T10:00:00Z", "cancelled");

        Assert.That(
            await GetCounts("/rooms"),
            Is.EqualTo(
                new[]
                {
                    (Wisla, 2),
                    (Odra, 1),
                    (Warta, 0),
                    (Narew, 0),
                    (Pilica, 0),
                    (Tejo, 3),
                    (Douro, 0),
                    (Sado, 1),
                }
            )
        );
    }

    [Test]
    public async Task Active_rooms_are_listed_with_zero_when_there_are_no_bookings()
    {
        Assert.That(
            await GetCounts("/rooms"),
            Is.EqualTo(
                new[] { Wisla, Odra, Warta, Narew, Pilica, Tejo, Douro, Sado }.Select(id => (id, 0))
            )
        );
    }

    [TestCase("2026-11-23T04:59:59Z", 1)]
    [TestCase("2026-11-23T05:00:00Z", 2)]
    public async Task Warsaw_week_changes_on_monday_at_six_local_time(string now, int expected)
    {
        app.Clock.AdjustTime(Utc(now));
        await AddBooking(Wisla, "2026-11-20T10:00:00Z");
        await AddBooking(Wisla, "2026-11-24T10:00:00Z");
        await AddBooking(Wisla, "2026-11-25T10:00:00Z");

        Assert.That((await GetCounts("/rooms?officeId=1"))[0], Is.EqualTo((Wisla, expected)));
    }

    [Test]
    public async Task Week_bounds_follow_the_daylight_saving_change()
    {
        app.Clock.AdjustTime(Utc("2026-10-21T10:00:00Z"));
        await AddBooking(Wisla, "2026-10-19T03:59:59Z");
        await AddBooking(Wisla, "2026-10-19T04:00:00Z");
        await AddBooking(Wisla, "2026-10-26T04:59:59Z");
        await AddBooking(Wisla, "2026-10-26T05:00:00Z");

        Assert.That((await GetCounts("/rooms?officeId=1"))[0], Is.EqualTo((Wisla, 2)));
    }

    [Test]
    public async Task Office_and_equipment_filters_keep_the_counts()
    {
        await AddBooking(Wisla, "2026-11-25T10:00:00Z");
        await AddBooking(Tejo, "2026-11-19T10:00:00Z");

        Assert.That(
            await GetCounts("/rooms?officeId=2"),
            Is.EqualTo(new[] { (Tejo, 1), (Douro, 0), (Sado, 0) })
        );
        Assert.That(
            await GetCounts("/rooms?equipment=PROJEKTOR"),
            Is.EqualTo(new[] { (Wisla, 1), (Tejo, 1) })
        );
        Assert.That(
            await GetCounts("/rooms?officeId=1&equipment=Projektor"),
            Is.EqualTo(new[] { (Wisla, 1) })
        );
    }

    [TestCase("/offices")]
    [TestCase("/rooms/1/availability?date=2026-11-25")]
    [TestCase("/bookings?mine=true")]
    public async Task Other_routes_do_not_return_the_count(string path)
    {
        await AddBooking(Wisla, "2026-11-25T10:00:00Z");

        using var response = await client.GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var items = await response.Content.ReadFromJsonAsync<JsonElement[]>();
        Assert.That(items, Is.Not.Empty);
        Assert.That(
            items!.Any(item => item.TryGetProperty("weekly_booking_count", out _)),
            Is.False
        );
    }

    private async Task<(int Id, int Count)[]> GetCounts(string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!
            .Select(room =>
                (
                    room.GetProperty("id").GetInt32(),
                    room.GetProperty("weekly_booking_count").GetInt32()
                )
            )
            .ToArray();
    }

    private async Task AddBooking(int roomId, string startsAt, string status = "confirmed")
    {
        var start = Utc(startsAt).UtcDateTime;
        await using var connection = app.Services.GetRequiredService<Db>().Open();
        await connection.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc) "
                + "VALUES(@roomId,1,1,'Weekly count',1,@start,@end,@status,0,@created)",
            new
            {
                roomId,
                start,
                end = start.AddHours(1),
                status,
                created = start.AddDays(-2),
            }
        );
    }

    private static DateTimeOffset Utc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
}
