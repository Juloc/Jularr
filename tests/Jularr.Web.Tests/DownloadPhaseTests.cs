using Base.Ui;
using Jularr.Backend.Data.Enums.Operation;
using Jularr.Web.Pages;

namespace Jularr.Web.Tests;

public sealed class DownloadPhaseTests
{
    [Theory]
    [InlineData(OperationStatusType.Running, DownloadStateType.Downloading, false, false, "ph-loading", Ic.Download, "downloads.state.downloading")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Verifying, false, false, "ph-checking", Ic.Search, "downloads.state.verifying")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Repairing, false, false, "ph-repairing", Ic.Bolt, "downloads.state.repairing")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Extracting, false, false, "ph-unpacking", Ic.Archive, "downloads.state.extracting")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Moving, false, false, "ph-sorting", Ic.Folder, "downloads.state.sorting")]
    [InlineData(OperationStatusType.Running, DownloadStateType.PostProcessing, false, false, "ph-sorting", Ic.Folder, "downloads.state.sorting")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Completed, false, false, "ph-sorting", Ic.Folder, "downloads.state.sorting")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Paused, false, false, "ph-paused", Ic.Pause, "downloads.state.paused")]
    [InlineData(OperationStatusType.Queued, DownloadStateType.Queued, false, false, "ph-waiting", Ic.Clock, "downloads.state.queued")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Resolving, false, false, "ph-waiting", Ic.Clock, "downloads.state.resolving")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Downloading, false, true, "ph-waiting", Ic.Clock, "downloads.state.vpn")]
    [InlineData(OperationStatusType.Running, DownloadStateType.Completed, true, false, "ph-failed", Ic.Alert, "downloads.state.waiting")]
    [InlineData(OperationStatusType.Failed, DownloadStateType.Downloading, false, false, "ph-failed", Ic.X, "downloads.state.failed")]
    [InlineData(OperationStatusType.Completed, DownloadStateType.Completed, false, false, "ph-finished", Ic.CheckCircle, "downloads.state.completed")]
    public void APhaseHasItsColourItsIconAndItsWord(OperationStatusType status, DownloadStateType state, bool needsPerson, bool waitsForVpn, string css, string icon, string textKey)
    {
        var mark = DownloadPhases.Mark(DownloadPhases.Of(status, state, needsPerson, waitsForVpn), state, waitsForVpn);

        Assert.Equal((css, icon, textKey), (mark.Css, mark.Icon, mark.TextKey));
    }
}
