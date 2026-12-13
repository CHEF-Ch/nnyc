using NnycHost;

internal static class PrivacyTests
{
    private sealed class TestClock : TimeProvider
    {
        internal long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    internal static void RunWithMessages(Func<Task> run)
    {
        using var pump = new Control();
        pump.CreateControl();
        Exception? failure = null;
        pump.BeginInvoke(async () =>
        {
            try { await run(); }
            catch (Exception ex) { failure = ex; }
            finally { Application.ExitThread(); }
        });
        Application.Run();
        if (failure != null) throw new Exception("Privacy acceptance failed", failure);
    }

    internal static async Task RunAsync()
    {
        var clock = new TestClock();
        Rectangle[] displays = [new(-12000, -12000, 80, 80)];
        using var curtain = new PrivacyCurtain(new PrivacyScreensavers(
            Path.Combine(AppContext.BaseDirectory, "fixture-screens")), clock, () => displays);
        string owner = Guid.NewGuid().ToString();
        Task<string> Send(string op) => curtain.DispatchAsync(op, owner, CancellationToken.None);
        if (await Send("privacy-on") != "on") throw new Exception("No cover");
        for (int i = 1; i <= 16; i++)
        {
            clock.Seconds += 10;
            if (i == 3) displays = [new(-12000,-12000,96,96), new(-13000,-12000,80,80)];
            if (i == 5) displays = [new(-12000,-12000,80,80)];
            if (i == 8)
            {
                var cover = Application.OpenForms.Cast<Form>().Single(form => form.Bounds == displays[0]);
                cover.Hide();
            }
            curtain.CheckLease();
            foreach (var display in displays)
                if (!Application.OpenForms.Cast<Form>().Any(form => form.Visible && form.Bounds == display))
                    throw new Exception("Missing cover after display change or hide");
            if (await Send("privacy-renew") != "on") throw new Exception("Dropped live lease");
        }
        clock.Seconds += 59;
        curtain.CheckLease();
        if (!curtain.InUse) throw new Exception("Premature expiry");
        clock.Seconds++;
        if (await Send("privacy-renew") != "off" || curtain.InUse) throw new Exception("Expired lease resurrected");
        if (await Send("privacy-on") != "on" || await Send("privacy-end") != "off" || curtain.InUse)
            throw new Exception("Explicit disconnect did not restore the display");
        Console.WriteLine("PASS privacy cover across 160s, display changes, hide, 60s expiry and explicit release.");
    }
}
