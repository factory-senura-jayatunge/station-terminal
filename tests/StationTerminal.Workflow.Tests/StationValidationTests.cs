namespace StationTerminal.Workflow.Tests;

/// <summary>Station files that break the catalog's rules are rejected with a message that says what to fix.</summary>
public class StationValidationTests
{
    private static string Replace(string from, string to)
    {
        Assert.Contains(from, Repo.SmallStation);
        return Repo.SmallStation.Replace(from, to);
    }

    private static void AssertIssue(string json, string expected)
    {
        var issues = Repo.Issues(json);
        Assert.True(issues.Any(i => i.Message.Contains(expected, StringComparison.Ordinal)),
            $"expected an issue containing \"{expected}\" but got:{Environment.NewLine}{string.Join(Environment.NewLine, issues)}");
    }

    [Fact]
    public void TheSmallStationIsValid()
    {
        Assert.Empty(Repo.Issues(Repo.SmallStation));
    }

    [Fact]
    public void UnknownActivityTypeIsRejected()
    {
        AssertIssue(Replace("\"type\": \"ScanContinue\"", "\"type\": \"ScanContinueTwice\""), "unknown activity type 'ScanContinueTwice'");
    }

    [Fact]
    public void UnknownParameterIsRejectedAndTheKnownOnesAreListed()
    {
        AssertIssue(Replace("\"continueCode\": \"GO\"", "\"continueCode\": \"GO\", \"beep\": true"), "unknown parameter 'beep'; ScanContinue takes: prompt, continueCode, maxAttempts");
    }

    [Fact]
    public void MissingRequiredParameterIsRejected()
    {
        AssertIssue(Replace("\"permission\": \"quality-release\"", "\"maxAttempts\": 2"), "CheckWorkerPermission needs the parameter 'permission'");
    }

    [Fact]
    public void WrongValueKindIsRejected()
    {
        AssertIssue(Replace("\"gridRows\": 4", "\"gridRows\": \"four\""), "parameter 'gridRows' expected a whole number");
        AssertIssue(Replace("\"gridRows\": 4", "\"gridRows\": 40"), "parameter 'gridRows' must be at most 26");
    }

    [Fact]
    public void UnknownPlcTagIsRejected()
    {
        AssertIssue(Replace("\"releaseTag\": \"Release\"", "\"releaseTag\": \"Relase\""), "unknown PLC tag 'Relase'; this station declares: Stop, Release, ReleaseAck");
    }

    [Fact]
    public void InvalidPlcAddressIsRejected()
    {
        AssertIssue(Replace("\"coil:1\"", "\"coil:70000\""), "PLC tag 'Stop': the address is");
    }

    [Fact]
    public void DuplicateIdIsRejected()
    {
        AssertIssue(Replace("\"id\": \"scan-continue\"", "\"id\": \"downtime\""), "the id is already used on line");
    }

    [Fact]
    public void ConditionBeforeTheOrderIsScannedIsRejected()
    {
        AssertIssue(Replace("{ \"id\": \"scan-order\", \"type\": \"ScanWorkOrder\", \"parameters\": { \"barcodePattern\": \"^WO\" } },", string.Empty),
            "an activity that scans the order must come before it");
    }

    [Fact]
    public void InvalidRegularExpressionIsRejected()
    {
        AssertIssue(Replace("\"barcodePattern\": \"^WO\"", "\"barcodePattern\": \"^WO[\""), "is not a valid regular expression");
    }

    [Fact]
    public void UnknownKeyOnAnActivityIsRejected()
    {
        AssertIssue(Replace("\"id\": \"release\",", "\"id\": \"release\", \"enabled\": false,"), "unknown key 'enabled'");
    }

    [Fact]
    public void UnknownConditionIsRejected()
    {
        AssertIssue(Replace("\"when\": { \"partsGroup\": [\"1563_FSL\"] }", "\"when\": { \"plant\": [\"B\"] }"), "unknown key 'plant'");
    }

    [Fact]
    public void SecondDowntimeHandlingIsRejected()
    {
        AssertIssue(Replace("{ \"id\": \"release\",", "{ \"id\": \"downtime-2\", \"type\": \"DowntimeHandling\", \"parameters\": { \"stopTag\": \"Stop\" } }, { \"id\": \"release\","),
            "a station has at most 1 DowntimeHandling activity");
    }

    [Fact]
    public void IssuesCarryTheLineNumber()
    {
        var issue = Assert.Single(Repo.Issues(Replace("\"continueCode\": \"GO\"", "\"continueCode\": \"GO\", \"beep\": true")));
        Assert.Equal(9, issue.Line);
        Assert.StartsWith("test.json:9: activity 'scan-continue'", issue.ToString());
    }

    [Fact]
    public void DefaultsFromTheCatalogAreFilledIn()
    {
        var station = Repo.Station(Repo.SmallStation);
        var visualCheck = station.Find("visual-check")!;
        Assert.True(visualCheck.GetBool("nioOnDefect"));
        Assert.Equal("Scan your badge", station.Find("permission")!.GetString("prompt"));
    }
}
