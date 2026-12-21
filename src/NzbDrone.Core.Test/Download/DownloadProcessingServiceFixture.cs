using System;
using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Download
{
    [TestFixture]
    public class DownloadProcessingServiceFixture : CoreTest<DownloadProcessingService>
    {
        [TestCase(TrackedDownloadState.Importing, TrackedDownloadState.ImportPending, 2)]
        [TestCase(TrackedDownloadState.Imported, TrackedDownloadState.Imported, 1)]
        [TestCase(TrackedDownloadState.ImportBlocked, TrackedDownloadState.ImportBlocked, 1)]
        public void should_retry_only_aborted_imports(TrackedDownloadState stateOnError, TrackedDownloadState expectedState, int calls)
        {
            var download = new TrackedDownload
            {
                DownloadItem = new DownloadClientItem { Title = "Season pack", Status = DownloadItemStatus.Completed },
                State = TrackedDownloadState.ImportPending,
                IsTrackable = true
            };

            Mocker.GetMock<IConfigService>().SetupGet(s => s.EnableCompletedDownloadHandling).Returns(true);
            Mocker.GetMock<ITrackedDownloadService>().Setup(s => s.GetTrackedDownloads())
                .Returns(new List<TrackedDownload> { download });
            Mocker.GetMock<ICompletedDownloadService>().Setup(s => s.Import(download))
                .Callback(() =>
                {
                    download.State = stateOnError;
                    throw new InvalidOperationException("Test import failure");
                });

            Subject.Execute(new ProcessMonitoredDownloadsCommand());
            download.State.Should().Be(expectedState);
            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            Mocker.GetMock<ICompletedDownloadService>().Verify(s => s.Import(download), Times.Exactly(calls));
            Mocker.GetMock<IEventAggregator>().Verify(s => s.PublishEvent(It.IsAny<DownloadCanBeRemovedEvent>()), Times.Never());
        }

        [TestCase(DownloadItemStatus.Downloading)]
        [TestCase(DownloadItemStatus.Queued)]
        [TestCase(DownloadItemStatus.Warning)]
        public void should_revalidate_a_pending_import_if_client_no_longer_reports_completion(DownloadItemStatus status)
        {
            var download = new TrackedDownload
            {
                DownloadItem = new DownloadClientItem { Status = status },
                State = TrackedDownloadState.ImportPending,
                IsTrackable = true
            };

            Mocker.GetMock<IConfigService>().SetupGet(s => s.EnableCompletedDownloadHandling).Returns(true);
            Mocker.GetMock<ITrackedDownloadService>().Setup(s => s.GetTrackedDownloads())
                .Returns(new List<TrackedDownload> { download });

            Subject.Execute(new ProcessMonitoredDownloadsCommand());

            download.State.Should().Be(TrackedDownloadState.Downloading);
            Mocker.GetMock<ICompletedDownloadService>().Verify(s => s.Import(download), Times.Never());
        }
    }
}
