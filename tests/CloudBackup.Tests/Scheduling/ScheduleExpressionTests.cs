using CloudBackup.Domain.Configuration;
using CloudBackup.Domain.Enums;
using CloudBackup.Domain.Scheduling;

namespace CloudBackup.Tests.Scheduling;

public class ScheduleExpressionTests
{
    [Fact]
    public void Daily_and_weekly_and_hourly_build_five_fields()
    {
        var daily = new ScheduleSettings { Frequency = ScheduleFrequency.Daily, TimeOfDay = "2:05" };
        daily.Normalize();
        var weekly = new ScheduleSettings
        {
            Frequency = ScheduleFrequency.Weekly,
            TimeOfDay = "02:00",
            DaysOfWeek = [DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Monday]
        };
        weekly.Normalize();
        var hourly = new ScheduleSettings { Frequency = ScheduleFrequency.Hourly, IntervalHours = 6 };
        hourly.Normalize();

        Assert.Equal("05 2 * * *", ScheduleExpression.ToCron(daily));
        Assert.Equal("00 2 * * 1,5", ScheduleExpression.ToCron(weekly));
        Assert.Equal("0 */6 * * *", ScheduleExpression.ToCron(hourly));
        Assert.Equal("Às 02:00, em segunda e sexta.", ScheduleExpression.Describe(weekly));
    }

    [Fact]
    public void Custom_cron_rejects_shell_characters_and_keeps_a_valid_expression()
    {
        var invalid = new ScheduleSettings
        {
            Frequency = ScheduleFrequency.CustomCron,
            CustomCronExpression = "0 2 * * *; rm -rf /"
        };
        var valid = new ScheduleSettings
        {
            Frequency = ScheduleFrequency.CustomCron,
            CustomCronExpression = "15  3 * * 1,5"
        };

        Assert.Contains("cinco campos", Assert.Single(invalid.Validate()), StringComparison.Ordinal);
        Assert.Empty(valid.Validate());
        Assert.Equal("15 3 * * 1,5", ScheduleExpression.ToCron(valid));
    }

    [Fact]
    public void Legacy_custom_time_becomes_daily_and_legacy_cron_stays_custom()
    {
        var time = new ScheduleSettings
        {
            Frequency = ScheduleFrequency.CustomCron,
            CronOrTimeExpression = "03:30"
        };
        var cron = new ScheduleSettings
        {
            Frequency = ScheduleFrequency.CustomCron,
            CronOrTimeExpression = "15 3 * * 1,5"
        };

        time.Normalize();
        cron.Normalize();

        Assert.Equal(ScheduleFrequency.Daily, time.Frequency);
        Assert.Equal("03:30", time.TimeOfDay);
        Assert.Equal(ScheduleFrequency.CustomCron, cron.Frequency);
        Assert.Equal("15 3 * * 1,5", cron.CustomCronExpression);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(24)]
    public void Hourly_interval_outside_one_to_twenty_three_is_rejected(int hours)
    {
        var settings = new ScheduleSettings { Frequency = ScheduleFrequency.Hourly, IntervalHours = hours };

        Assert.Contains("entre 1 e 23", Assert.Single(settings.Validate()), StringComparison.Ordinal);
    }
}
