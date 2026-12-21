using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.EpisodeImport;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.Tv;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Download.CompletedDownloadServiceTests
{
    [TestFixture]
    public class ImportFixture : CoreTest<CompletedDownloadService>
    {
        private TrackedDownload _trackedDownload;
        private Episode _episode1;
        private Episode _episode2;
        private Episode _episode3;

        [SetUp]
        public void Setup()
        {
            _episode1 = new Episode { Id = 1, SeasonNumber = 1, EpisodeNumber = 1 };
            _episode2 = new Episode { Id = 2, SeasonNumber = 1, EpisodeNumber = 2 };
            _episode3 = new Episode { Id = 2, SeasonNumber = 1, EpisodeNumber = 3 };

            var completed = Builder<DownloadClientItem>.CreateNew()
                                                    .With(h => h.Status = DownloadItemStatus.Completed)
                                                    .With(h => h.OutputPath = new OsPath(@"C:\DropFolder\MyDownload".AsOsAgnostic()))
                                                    .With(h => h.Title = "Drone.S01E01.HDTV")
                                                    .Build();

            var remoteEpisode = BuildRemoteEpisode();

            _trackedDownload = Builder<TrackedDownload>.CreateNew()
                    .With(c => c.State = TrackedDownloadState.Downloading)
                    .With(c => c.DownloadItem = completed)
                    .With(c => c.RemoteEpisode = remoteEpisode)
                    .Build();

            Mocker.GetMock<IDownloadClient>()
              .SetupGet(c => c.Definition)
              .Returns(new DownloadClientDefinition { Id = 1, Name = "testClient" });

            Mocker.GetMock<IProvideDownloadClient>()
                  .Setup(c => c.Get(It.IsAny<int>()))
                  .Returns(Mocker.GetMock<IDownloadClient>().Object);

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.MostRecentForDownloadId(_trackedDownload.DownloadItem.DownloadId))
                  .Returns(new EpisodeHistory());

            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetSeries("Drone.S01E01.HDTV"))
                  .Returns(remoteEpisode.Series);

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                  .Returns(new List<EpisodeHistory>());

            Mocker.GetMock<IProvideImportItemService>()
                  .Setup(s => s.ProvideImportItem(It.IsAny<DownloadClientItem>(), It.IsAny<DownloadClientItem>()))
                  .Returns<DownloadClientItem, DownloadClientItem>((i, p) => i);

            Mocker.GetMock<IEpisodeService>()
                .Setup(s => s.GetEpisodes(It.IsAny<IEnumerable<int>>()))
                .Returns(new List<Episode>());
        }

        private RemoteEpisode BuildRemoteEpisode()
        {
            return new RemoteEpisode
            {
                Series = new Series { Path = @"C:\TV\Drone".AsOsAgnostic() },
                Episodes = new List<Episode>
                {
                    _episode1
                }
            };
        }

        private void GivenLibraryFilesForExpectedEpisodes(bool exists = true)
        {
            var series = _trackedDownload.RemoteEpisode.Series;
            var episodes = _trackedDownload.RemoteEpisode.Episodes
                .Select(episode => new Episode { Id = episode.Id, EpisodeFileId = episode.Id })
                .ToList();
            var files = episodes.Select(episode => new EpisodeFile
            {
                Id = episode.Id,
                SeriesId = series.Id,
                RelativePath = $"{episode.Id}.mkv"
            }).ToList();

            Mocker.GetMock<IEpisodeService>().Setup(service => service.GetEpisodes(It.IsAny<IEnumerable<int>>())).Returns(episodes);
            Mocker.GetMock<IMediaFileService>().Setup(service => service.GetFiles(It.IsAny<IEnumerable<int>>())).Returns(files);
            foreach (var file in files)
            {
                Mocker.GetMock<IDiskProvider>().Setup(disk => disk.FileExists(Path.Combine(series.Path, file.RelativePath))).Returns(exists);
            }
        }

        private void GivenABadlyNamedDownload()
        {
            _trackedDownload.DownloadItem.DownloadId = "1234";
            _trackedDownload.DownloadItem.Title = "Droned Pilot"; // Set a badly named download
            Mocker.GetMock<IHistoryService>()
               .Setup(s => s.MostRecentForDownloadId(It.Is<string>(i => i == "1234")))
               .Returns(new EpisodeHistory() { SourceTitle = "Droned S01E01" });

            Mocker.GetMock<IParsingService>()
               .Setup(s => s.GetSeries(It.IsAny<string>()))
               .Returns((Series)null);

            Mocker.GetMock<IParsingService>()
                .Setup(s => s.GetSeries("Droned S01E01"))
                .Returns(BuildRemoteEpisode().Series);
        }

        private void GivenSeriesMatch()
        {
            Mocker.GetMock<IParsingService>()
                  .Setup(s => s.GetSeries(It.IsAny<string>()))
                  .Returns(_trackedDownload.RemoteEpisode.Series);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void should_explain_incomplete_already_imported_download_without_completing_it(bool mixedRejections, bool completeHistory)
        {
            _trackedDownload.RemoteEpisode.Release = new ReleaseInfo();
            var rejectedImportService = Mocker.Resolve<RejectedImportService>();
            Mocker.GetMock<IRejectedImportService>()
                .Setup(s => s.Process(It.IsAny<TrackedDownload>(), It.IsAny<ImportResult>()))
                .Returns<TrackedDownload, ImportResult>((download, result) => rejectedImportService.Process(download, result));

            var alreadyImported = new ImportResult(
                new ImportDecision(
                    new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } },
                    new ImportRejection(ImportRejectionReason.EpisodeAlreadyImported, "Already imported")),
                "Already imported");
            var results = new List<ImportResult> { alreadyImported };
            if (mixedRejections)
            {
                results.Add(new ImportResult(
                    new ImportDecision(
                        new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } },
                        new ImportRejection(ImportRejectionReason.Unknown, "Unknown file")),
                    "Unknown file"));
            }

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                .Setup(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                .Returns(results);
            Mocker.GetMock<ITrackedDownloadAlreadyImported>()
                .Setup(s => s.IsImported(_trackedDownload, It.IsAny<List<EpisodeHistory>>()))
                .Returns(completeHistory);
            GivenLibraryFilesForExpectedEpisodes();

            Subject.Import(_trackedDownload);

            if (completeHistory)
            {
                _trackedDownload.State.Should().Be(TrackedDownloadState.Imported);
                _trackedDownload.StatusMessages.Should().BeEmpty();
            }
            else
            {
                _trackedDownload.State.Should().Be(TrackedDownloadState.ImportBlocked);
                _trackedDownload.StatusMessages[0].Messages.Any(m => m.Contains("Manual Import")).Should().Be(!mixedRejections);
                _trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().Contain("Already imported");
                Mocker.GetMock<IEventAggregator>()
                    .Verify(v => v.PublishEvent<DownloadCompletedEvent>(It.IsAny<DownloadCompletedEvent>()), Times.Never());
                _trackedDownload.PreserveFilesOnFailure.Should().BeFalse();
            }
        }

        [Test]
        public void should_keep_rejection_handler_for_file_with_already_imported_and_dangerous_rejections()
        {
            var result = new ImportResult(
                new ImportDecision(
                    new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } },
                    new ImportRejection(ImportRejectionReason.EpisodeAlreadyImported, "Already imported"),
                    new ImportRejection(ImportRejectionReason.DangerousFile, "Dangerous file")),
                "Already imported",
                "Dangerous file");
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                .Setup(s => s.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                .Returns(new List<ImportResult> { result });
            Mocker.GetMock<IRejectedImportService>()
                .Setup(s => s.Process(_trackedDownload, result))
                .Returns(true);

            Subject.Import(_trackedDownload);

            Mocker.GetMock<IRejectedImportService>().Verify(s => s.Process(_trackedDownload, result), Times.Once());
            _trackedDownload.State.Should().NotBe(TrackedDownloadState.Imported);
            _trackedDownload.StatusMessages.SelectMany(m => m.Messages).Should().NotContain(m => m.Contains("Manual Import"));
        }

        [Test]
        public void should_not_mark_as_imported_if_all_files_were_rejected()
        {
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } }, new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")), "Test Failure"),

                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E02.mkv", Episodes = { _episode2 } }, new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")), "Test Failure")
                           });

            Subject.Import(_trackedDownload);

            Mocker.GetMock<IEventAggregator>()
                .Verify(v => v.PublishEvent<DownloadCompletedEvent>(It.IsAny<DownloadCompletedEvent>()), Times.Never());

            AssertNotImported();
        }

        [Test]
        public void should_not_mark_as_imported_if_no_episodes_were_parsed()
        {
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } }, new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")), "Test Failure"),

                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E02.mkv", Episodes = { _episode2 } }, new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")), "Test Failure")
                           });

            _trackedDownload.RemoteEpisode.Episodes.Clear();

            Subject.Import(_trackedDownload);

            AssertNotImported();
        }

        [Test]
        public void should_not_mark_as_imported_if_all_files_were_skipped()
        {
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = { _episode1 } }), "Test Failure"),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E02.mkv", Episodes = { _episode2 } }), "Test Failure")
                           });

            Subject.Import(_trackedDownload);

            AssertNotImported();
        }

        [Test]
        public void should_not_mark_as_imported_if_some_of_episodes_were_not_imported()
        {
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { _episode1, _episode2, new Episode { Id = 3 } };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" })),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" }), "Test Failure"),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" }), "Test Failure")
                           });

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                  .Returns(new List<EpisodeHistory>());

            Subject.Import(_trackedDownload);

            AssertNotImported();
        }

        [Test]
        public void should_not_mark_as_imported_if_some_of_episodes_were_not_imported_including_history()
        {
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { _episode1, _episode2, new Episode { Id = 3 } };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" })),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" }), "Test Failure"),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" }), "Test Failure")
                           });

            var history = Builder<EpisodeHistory>.CreateListOfSize(2)
                                                  .BuildList();

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                  .Returns(history);

            Mocker.GetMock<ITrackedDownloadAlreadyImported>()
                  .Setup(s => s.IsImported(_trackedDownload, history))
                  .Returns(true);

            Subject.Import(_trackedDownload);

            AssertNotImported();
        }

        [Test]
        public void should_mark_as_imported_if_all_episodes_were_imported()
        {
            var episode1 = new Episode { Id = 1 };
            var episode2 = new Episode { Id = 2 };
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { episode1, episode2 };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = new List<Episode> { episode1 } })),

                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E02.mkv", Episodes = new List<Episode> { episode2 } }))
                           });

            Subject.Import(_trackedDownload);

            AssertImported();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void should_not_complete_a_partial_import_without_valid_episode_ids(bool invalidIds)
        {
            _trackedDownload.RemoteEpisode.Episodes = invalidIds
                ? new List<Episode> { new Episode(), new Episode() }
                : new List<Episode>();

            var results = new List<ImportResult>
            {
                new ImportResult(new ImportDecision(new LocalEpisode { Episodes = { invalidIds ? new Episode() : _episode1 } })),
                new ImportResult(new ImportDecision(new LocalEpisode { Episodes = { _episode2 } }), "Rejected sibling")
            };

            Subject.VerifyImport(_trackedDownload, results).Should().BeFalse();
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<DownloadCompletedEvent>()), Times.Never());
        }

        [TestCase(1, false)]
        [TestCase(2, true)]
        [TestCase(3, false)]
        public void should_count_expected_episode_ids_instead_of_imported_file_counts(int secondEpisodeId, bool imported)
        {
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { _episode1, _episode2 };
            var results = new List<ImportResult>
            {
                new ImportResult(new ImportDecision(new LocalEpisode { Episodes = { _episode1 } })),
                new ImportResult(new ImportDecision(new LocalEpisode { Episodes = { new Episode { Id = secondEpisodeId } } }))
            };

            Subject.VerifyImport(_trackedDownload, results).Should().Be(imported);
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<DownloadCompletedEvent>()),
                imported ? Times.Once() : Times.Never());
        }

        [Test]
        public void should_mark_as_imported_if_all_episodes_were_imported_including_history()
        {
            var episode1 = new Episode { Id = 1 };
            var episode2 = new Episode { Id = 2 };
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { episode1, episode2 };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                .Returns(new List<ImportResult>
                {
                    new ImportResult(
                        new ImportDecision(
                            new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = new List<Episode> { episode1 } })),

                    new ImportResult(
                        new ImportDecision(
                            new LocalEpisode { Path = @"C:\TestPath\Droned.S01E02.mkv", Episodes = new List<Episode> { episode2 } }), "Test Failure")
                });

            var history = Builder<EpisodeHistory>.CreateListOfSize(2)
                                                  .BuildList();

            Mocker.GetMock<IHistoryService>()
                  .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                  .Returns(history);

            Mocker.GetMock<ITrackedDownloadAlreadyImported>()
                  .Setup(s => s.IsImported(It.IsAny<TrackedDownload>(), It.IsAny<List<EpisodeHistory>>()))
                  .Returns(true);

            GivenLibraryFilesForExpectedEpisodes();
            Subject.Import(_trackedDownload);

            AssertImported();
        }

        [Test]
        public void should_not_complete_from_history_after_an_episode_file_is_lost()
        {
            Mocker.GetMock<ITrackedDownloadAlreadyImported>()
                .Setup(service => service.IsImported(_trackedDownload, It.IsAny<List<EpisodeHistory>>()))
                .Returns(true);
            GivenLibraryFilesForExpectedEpisodes(false);

            Subject.VerifyImport(_trackedDownload, new List<ImportResult>()).Should().BeFalse();
            Mocker.GetMock<IEventAggregator>().Verify(events => events.PublishEvent(It.IsAny<DownloadCompletedEvent>()), Times.Never());
        }

        [Test]
        public void should_mark_as_imported_if_double_episode_file_is_imported()
        {
            var episode1 = new Episode { Id = 1 };
            var episode2 = new Episode { Id = 2 };
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { episode1, episode2 };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(
                                   new ImportDecision(
                                       new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01-E02.mkv", Episodes = new List<Episode> { episode1, episode2 } }))
                           });

            Subject.Import(_trackedDownload);

            AssertImported();
        }

        [Test]
        public void should_mark_as_imported_if_all_episodes_were_imported_but_extra_files_were_not()
        {
            GivenSeriesMatch();

            _trackedDownload.RemoteEpisode.Episodes = new List<Episode>
                                                      {
                                                          _episode1
                                                      };

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = _trackedDownload.RemoteEpisode.Episodes })),
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv" }), "Test Failure")
                           });

            Subject.Import(_trackedDownload);

            AssertImported();
        }

        [Test]
        public void should_mark_as_imported_if_the_download_can_be_tracked_using_the_source_seriesid()
        {
            GivenABadlyNamedDownload();

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                  .Setup(v => v.ProcessPath(It.IsAny<string>(), It.IsAny<ImportMode>(), It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                  .Returns(new List<ImportResult>
                           {
                               new ImportResult(new ImportDecision(new LocalEpisode { Path = @"C:\TestPath\Droned.S01E01.mkv", Episodes = _trackedDownload.RemoteEpisode.Episodes }))
                           });

            Mocker.GetMock<ISeriesService>()
                  .Setup(v => v.GetSeries(It.IsAny<int>()))
                  .Returns(BuildRemoteEpisode().Series);

            Subject.Import(_trackedDownload);

            AssertImported();
        }

        [Test]
        public void should_not_automatically_fail_usenet_download()
        {
            GivenBelowMinimumDownloads();
            _trackedDownload.Protocol = DownloadProtocol.Usenet;

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
            _trackedDownload.PreserveFilesOnFailure.Should().BeFalse();
        }

        private List<ImportResult> GivenBelowMinimumDownloads()
        {
            _trackedDownload.PreserveFilesOnFailure = false;
            _trackedDownload.Protocol = DownloadProtocol.Torrent;
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { _episode1, _episode2 };
            var results = _trackedDownload.RemoteEpisode.Episodes.Select(episode => new ImportResult(
                new ImportDecision(new LocalEpisode { Path = $"/downloads/{episode.Id}.mkv", Episodes = { episode } },
                    new ImportRejection(ImportRejectionReason.BelowMinimumCustomFormatScore, "Below minimum")), "Below minimum")).ToList();

            Mocker.GetMock<IDownloadedEpisodesImportService>()
                .Setup(s => s.ProcessPath(It.IsAny<string>(), ImportMode.Auto, It.IsAny<Series>(), It.IsAny<DownloadClientItem>()))
                .Returns(results);
            Mocker.GetMock<IHistoryService>()
                .Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                .Returns(_trackedDownload.RemoteEpisode.Episodes.Select(episode => new EpisodeHistory
                {
                    EpisodeId = episode.Id,
                    SeriesId = _trackedDownload.RemoteEpisode.Series.Id,
                    EventType = EpisodeHistoryEventType.Grabbed
                }).ToList());
            return results;
        }

        [Test]
        public void should_fail_all_below_minimum_pack_and_preserve_files()
        {
            GivenBelowMinimumDownloads();

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().Be(TrackedDownloadState.FailedPending);
            _trackedDownload.PreserveFilesOnFailure.Should().BeTrue();
            _trackedDownload.DownloadItem.CanBeRemoved.Should().BeTrue();
        }

        [Test]
        public void should_not_fail_ungrabbed_download()
        {
            GivenBelowMinimumDownloads();
            Mocker.GetMock<IHistoryService>().Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                .Returns(new List<EpisodeHistory>());

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
            _trackedDownload.PreserveFilesOnFailure.Should().BeFalse();
        }

        [TestCase(ImportRejectionReason.UnableToParse)]
        [TestCase(ImportRejectionReason.NotCustomFormatUpgrade)]
        [TestCase(ImportRejectionReason.EpisodeAlreadyImported)]
        [TestCase(ImportRejectionReason.FileLocked)]
        [TestCase(ImportRejectionReason.ConflictingEpisodeNumber)]
        public void should_not_fail_pack_with_other_rejections(ImportRejectionReason reason)
        {
            var results = GivenBelowMinimumDownloads();
            results[0] = new ImportResult(new ImportDecision(results[0].ImportDecision.LocalEpisode,
                new ImportRejection(reason, "Other reason")), "Other reason");

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        [Test]
        public void should_not_fail_pack_with_successful_import()
        {
            var results = GivenBelowMinimumDownloads();
            results[0] = new ImportResult(new ImportDecision(results[0].ImportDecision.LocalEpisode));

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        [Test]
        public void should_not_fail_pack_with_missing_expected_episode()
        {
            var results = GivenBelowMinimumDownloads();
            results.RemoveAt(0);

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        [Test]
        public void should_not_fail_incomplete_download()
        {
            GivenBelowMinimumDownloads();
            _trackedDownload.DownloadItem.Status = DownloadItemStatus.Downloading;

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        [Test]
        public void should_not_fail_library_files()
        {
            var results = GivenBelowMinimumDownloads();
            results[0].ImportDecision.LocalEpisode.ExistingFile = true;

            Subject.Import(_trackedDownload);

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        private List<ImportResult> GivenZeroFilledDownload()
        {
            var results = GivenBelowMinimumDownloads();
            _trackedDownload.RemoteEpisode.Series.Id = 42;
            _trackedDownload.RemoteEpisode.Episodes = new List<Episode> { _episode1 };
            var local = new LocalEpisode { Path = "/downloads/video.mkv", Size = 2 * 1024 * 1024, Series = _trackedDownload.RemoteEpisode.Series, Episodes = { _episode1 } };
            Mocker.GetMock<IHistoryService>().Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                .Returns(new List<EpisodeHistory> { new EpisodeHistory { SeriesId = 42, EpisodeId = 1, EventType = EpisodeHistoryEventType.Grabbed } });
            _trackedDownload.DownloadItem.RemainingSize = 0;
            _trackedDownload.DownloadItem.OutputPath = new OsPath("/downloads");
            _trackedDownload.HasZeroFilledVideo = false;
            results.Clear();
            results.Add(new ImportResult(new ImportDecision(local, new ImportRejection(ImportRejectionReason.ZeroFilledVideo, "Zero-filled video")), "Zero-filled video"));
            return results;
        }

        [Test]
        public void should_fail_zero_filled_video_and_preserve_payload()
        {
            GivenZeroFilledDownload();
            Subject.Import(_trackedDownload);
            _trackedDownload.State.Should().Be(TrackedDownloadState.FailedPending);
            _trackedDownload.PreserveFilesOnFailure.Should().BeTrue();
            _trackedDownload.HasZeroFilledVideo.Should().BeTrue();
        }

        [TestCase("library")]
        [TestCase("outside-download")]
        [TestCase("other-videos")]
        [TestCase("ungrabbed")]
        [TestCase("different-grab")]
        [TestCase("unmapped")]
        [TestCase("incomplete")]
        [TestCase("remaining-bytes")]
        [TestCase("usenet")]
        [TestCase("multiple-results")]
        [TestCase("multiple-episodes")]
        public void should_leave_uncertain_zero_filled_download_for_review(string scenario)
        {
            var results = GivenZeroFilledDownload();
            var local = results[0].ImportDecision.LocalEpisode;
            switch (scenario)
            {
                case "library":
                    local.ExistingFile = true;
                    break;
                case "outside-download":
                    local.Path = "/library/video.mkv";
                    break;
                case "other-videos":
                    local.OtherVideoFiles = true;
                    break;
                case "ungrabbed":
                    Mocker.GetMock<IHistoryService>().Setup(s => s.FindByDownloadId(It.IsAny<string>())).Returns(new List<EpisodeHistory>());
                    break;
                case "different-grab":
                    Mocker.GetMock<IHistoryService>().Setup(s => s.FindByDownloadId(It.IsAny<string>()))
                        .Returns(new List<EpisodeHistory> { new EpisodeHistory { SeriesId = 43, EpisodeId = 1, EventType = EpisodeHistoryEventType.Grabbed } });
                    break;
                case "unmapped":
                    local.Series = null;
                    break;
                case "incomplete":
                    _trackedDownload.DownloadItem.Status = DownloadItemStatus.Downloading;
                    break;
                case "remaining-bytes":
                    _trackedDownload.DownloadItem.RemainingSize = 1;
                    break;
                case "usenet":
                    _trackedDownload.Protocol = DownloadProtocol.Usenet;
                    break;
                case "multiple-results":
                    results.Add(results[0]);
                    break;
                case "multiple-episodes":
                    _trackedDownload.RemoteEpisode.Episodes.Add(_episode2);
                    break;
            }

            Subject.Import(_trackedDownload);
            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
            _trackedDownload.PreserveFilesOnFailure.Should().BeFalse();
        }

        [TestCase(ImportRejectionReason.SampleIndeterminate)]
        [TestCase(ImportRejectionReason.FileLocked)]
        [TestCase(ImportRejectionReason.UnableToParse)]
        [TestCase(ImportRejectionReason.ConflictingEpisodeNumber)]
        public void should_not_fail_generic_probe_errors_or_mixed_zero_filled_rejections(ImportRejectionReason reason)
        {
            var results = GivenZeroFilledDownload();
            var local = results[0].ImportDecision.LocalEpisode;
            results[0] = new ImportResult(new ImportDecision(local, new ImportRejection(reason, "Needs review")), "Needs review");
            Subject.Import(_trackedDownload);
            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);

            results[0] = new ImportResult(new ImportDecision(local, new ImportRejection(ImportRejectionReason.ZeroFilledVideo, "Zero-filled video"), new ImportRejection(reason, "Needs review")), "Needs review");
            Subject.Import(_trackedDownload);
            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
        }

        private void AssertNotImported()
        {
            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<DownloadCompletedEvent>()), Times.Never());

            _trackedDownload.State.Should().Be(TrackedDownloadState.ImportBlocked);
        }

        private void AssertImported()
        {
            Mocker.GetMock<IDownloadedEpisodesImportService>()
                .Verify(v => v.ProcessPath(_trackedDownload.DownloadItem.OutputPath.FullPath, ImportMode.Auto, _trackedDownload.RemoteEpisode.Series, _trackedDownload.DownloadItem), Times.Once());

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<DownloadCompletedEvent>()), Times.Once());

            _trackedDownload.State.Should().Be(TrackedDownloadState.Imported);
        }
    }
}
