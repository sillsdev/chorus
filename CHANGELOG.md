# Change Log

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/)
and this project adheres to [Semantic Versioning](http://semver.org/).

<!-- Available types of changes:
### Added
### Changed
### Fixed
### Deprecated
### Removed
### Security
-->

## [Unreleased]

### Added

- [SIL.Chorus.LibChorus] Add webm as additional audio file type
- [SIL.Chorus] Add ability to clone project without direct user interaction
- Add L10NSharp.Windows.Forms dependency for version 10.0.0-*
- [SIL.Chorus] Add `GetSharedProjectModel.OfferExistingCopyChoice`: getting a project that is already on this computer
  offers to open the existing copy, or to get a separate copy with or without Send/Receive, instead of deleting the
  download. From the Internet, where the server allows, this is asked before downloading; otherwise once the download
  arrives. The client must act on the answer, removing the shared history from a copy without Send/Receive (LT-22713)
- [SIL.Chorus] Add `GetSharedProjectModel.ReasonCopyCannotBeReplaced`: when a client sets it, the choice also offers to
  replace an existing copy with the download, which the client then does (LT-22713)
- [SIL.Chorus] With `OfferExistingCopyChoice`, a copy whose history differs from the server's but which syncs with the
  same server project is recognised as a copy from before the project was reset there, and the choice offers to replace
  it or to get a separate copy (LT-22713)
- [SIL.Chorus] Add `ExistingCopyChoiceDialog`, and `GetCloneFromInternetModel.ExistingCopies`, `ExistingCopiesFolder`,
  `ReasonCopyCannotBeReplaced`, `ExistingCopyChoice` and `ChosenExistingCopy` for the check before downloading
- [SIL.Chorus] Add `GetSharedProjectModel.ExtantRepoCopies`, which lists every local copy of each repository
- [SIL.Chorus.LibChorus] Add `HgRepository.GetRemoteIdentifier` and `HgRepository.SecondsBeforeTimeoutOnRemoteIdentifier`
- [SIL.Chorus.LibChorus] Add the `ExistingCopyChoice` enum, `CloneResult.ExistingCopyChoice` and
  `CloneResult.ChosenExistingCopy`, and `CloneResult` constructors that take them

### Changed

- Use UTF-8 in conflict details view
- [SIL.Chorus.LibChorus] Add ChorusStorage (the bundle cache) as an Excluded folder
- [SIL.Chorus.LibChorus] Changed HgResumeTransport LastKnownCommonBases to use Json serialization instead of BinaryFormatter
- Update SIL.Chorus.Mercurial dependency to version 7.0.1.93 which uses Python 3 and should be faster
- Update SIL.BuildTasks build-time dependency from version 3.0.0 to 4.0.0
- Update SIL.ReleaseTasks build-time dependency from version 3.0.0 to 4.0.0
- Update libPalaso dependency from version 15.0.0-* to 18.0.0
- Update Newtonsoft.Json dependency from version 13.0.2 to 13.0.4
- Update Microsoft.NET.Test.Sdk dependency from version 17.3.1 to 17.14.1
- Update System.Resources.Extensions dependency from version 6.0.0 to 10.0.13
- Update NUnit test dependency from version 3.13.3 to 3.14.0
- Update icu.net dependency from version 3.0.0-* to 4.0.0
- Update L10NSharp dependency from version 8.0.0-beta0005 to 11.0.1
- [SIL.Chorus] Remove `emailForSubmissions` argument from `LocalizationManagerWinforms.Create` call (removed in L10NSharp 10)
- [SIL.Chorus.LibChorus] Read each revision's full hash from the existing `hg log` output instead of
  launching one `hg` process per revision to widen the short hash
- [SIL.Chorus.LibChorus] Skip the 100-continue handshake when sending a resumable push chunk, and read
  each chunk fully from the bundle rather than settling for a short read
- [SIL.Chorus.LibChorus] Compress push bundles with zstd rather than hg's bzip2 default
- [SIL.Chorus.LibChorus] Send resumable transport requests over one HttpClient per push, pull or clone, so
  connections are reused between chunks, and use HTTP/2 when an https server offers it (.NET 5+ only).
  Basic auth is sent with the first request (UTF-8 encoded), and credentials are re-sent after a redirect
  only to the same host and never over a downgrade from https to http
- [SIL.Chorus.LibChorus] Return from each `hg` call as soon as its output ends, rather than on the next
  100 ms poll, saving 30-80 ms per call

### Security

- [SIL.Chorus.LibChorus] Update System.ServiceModel.Primitives (netstandard2.0) from version 4.8.1 to 10.1.0, dropping the vulnerable System.Security.Cryptography.Xml 4.7.0 (GHSA-vh55-786g-wjwj) from the dependency graph
- Update NuGet.CommandLine (l10n packaging build tool) from version 6.7.0 to 6.14.3 (GHSA-68w7-72jg-6qpp)

### Removed

- [SIL.Chorus] Remove obsolete `ChorusSystem.SetUpLocalization(TranslationMemory, ...)` overload (TranslationMemory type removed in L10NSharp 10)
- [SIL.Chorus] Remove obsolete `ServerSettingsModel.IsQaServer`

### Fixed

- [SIL.Chorus.LibChorus] Match `range-element` on its `guid` rather than its `id`, so that renaming or respelling a range element merges as an edit instead of a deletion plus an addition
- Prevent S&R to Internet without full URL
- [SIL.Chorus.LibChorus] Correctly handle & and other special characters in passwords
- [SIL.Chorus] Fix collection-modified exception when UsbDrives property is read while background scan thread updates the list
- [SIL.Chorus.LibChorus] Fix null-key insertion when XML record identifier attribute is absent in XmlMergeService
- [SIL.Chorus.LibChorus] Fix crash in password encryption/decryption on non-Windows platforms and on Windows data-protection failure
- [SIL.Chorus.LibChorus] Fix IndexOutOfRangeException parsing ChorusHub query parameters without '=', and preserve values containing '='
- [SIL.Chorus.ChorusMergeModule] Update list of installed files for Mercurial 7, removing 81 old files and adding 356 new ones
- [SIL.Chorus.LibChorus] Only treat an HTTP status hg actually reported (e.g. `HTTP Error 404`) as that error; digits in the local path, project name or hg version no longer get misclassified as 400/403/404/500/502/503 errors

## [5.1.0] - 2023-03-07

### Changed

- [SIL.Chorus.ChorusMerge] Additionally build with .net 6
- [SIL.Chorus.LibChorus] Add netstandard 2.0

### Deprecated

- Chorus.FileTypeHandlers.lift.LiftUtils.LiftTimeFormatWithTimeZone (Use SIL.Extensions.DateTimeExtensions.ToLiftDateTimeFormat)

## [5.0.0] - 2022-09-13

### Added

- Add static bool ServerSettingsModel.IsPrivateServer to allow clients to select the private LanguageForge

### Fixed

- On Unauthorized Access of ChorusNotes, retry, then ignore; don't crash
- Use the correct password in request URL's
- Send/Receive settings dialog is now big enough to display its widgets without cutting them off

### Changed

- Speed up Send/Receive operations by caching hashes
- Update to the latest version of Palaso libraries (10.0.0)
- Use CrossPlatformSettingsProvider for settings (Requires migration to retain old settings; client's responsibility)
- When there is only one available Project, populate the Project ID combobox
- Update SIL.Chorus.Mercurial dependency to the latest version which looks for python2

## [4.0.0] - 2021-04-30

### Changed

- Create nuget packages

## [3.0.0] - non-nuget version

[Unreleased]: https://github.com/sillsdev/libpalaso/compare/v5.1.0...master

[5.1.0]: https://github.com/sillsdev/libpalaso/compare/v5.0.0...v5.1.0
[5.0.0]: https://github.com/sillsdev/libpalaso/compare/v4.0.0...v5.0.0
[4.0.0]: https://github.com/sillsdev/libpalaso/compare/v3.0.0...v4.0.0
