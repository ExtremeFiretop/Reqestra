## [4.76.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.76.0...v4.76.1) (2026-12-22)


### Bug Fixes

* reconcile Sonarr series creation and wait for metadata ([30cb62c](https://github.com/ExtremeFiretop/Reqestra/commit/30cb62cfba171b31abd5fff7938b12401190bc3a))



# [4.76.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.6...v4.76.0) (2026-12-22)


### Features

* support isolated Windows service updates ([917486a](https://github.com/ExtremeFiretop/Reqestra/commit/917486a0426c7374a099d5e53b5868645fed1f99))



## [4.75.6](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.5...v4.75.6) (2026-12-20)


### Bug Fixes

* **security:** modernize CSP compatibility ([d9b5502](https://github.com/ExtremeFiretop/Reqestra/commit/d9b5502954a531353cd36bb95c7ea7b5d5a3bbc6))



## [4.75.5](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.4...v4.75.5) (2026-12-11)


### Reverts

* Revert "ci: trace vulnerable Microsoft.Bcl.Cryptography dependency (#112)" ([6356020](https://github.com/ExtremeFiretop/Reqestra/commit/63560206958ac50c4363c7990a8da2314119b34b)), closes [#112](https://github.com/ExtremeFiretop/Reqestra/issues/112)



## [4.75.4](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.3...v4.75.4) (2026-12-11)


### Bug Fixes

* **security:** remediate vulnerable Microsoft.Bcl.Cryptography dependency ([#112](https://github.com/ExtremeFiretop/Reqestra/issues/112)) ([bcc0ee8](https://github.com/ExtremeFiretop/Reqestra/commit/bcc0ee870e5c9d644b793367666765d4062cbd7e))



## [4.75.3](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.2...v4.75.3) (2026-12-10)


### Bug Fixes

* **ci:** decouple native release publication from Docker completion ([e933931](https://github.com/ExtremeFiretop/Reqestra/commit/e9339310e5ee89aac096622c9cff43ae26ab2872))



## [4.75.2](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.1...v4.75.2) (2026-12-10)


### Bug Fixes

* **security:** handle historical prereleases in .NET servicing metadata ([#113](https://github.com/ExtremeFiretop/Reqestra/issues/113)) ([2163ee7](https://github.com/ExtremeFiretop/Reqestra/commit/2163ee7cb70622f66c6209c3ae438417418c65a4))
* **security:** service .NET 10 and enforce release runtime verification ([#112](https://github.com/ExtremeFiretop/Reqestra/issues/112), [#113](https://github.com/ExtremeFiretop/Reqestra/issues/113)) ([0a26c40](https://github.com/ExtremeFiretop/Reqestra/commit/0a26c407033c5f6bd260a45b50461983eb037127)), closes [#108](https://github.com/ExtremeFiretop/Reqestra/issues/108)
* **tests:** align servicing regressions with centralized security baseline ([#112](https://github.com/ExtremeFiretop/Reqestra/issues/112), [#113](https://github.com/ExtremeFiretop/Reqestra/issues/113)) ([27edc17](https://github.com/ExtremeFiretop/Reqestra/commit/27edc1784bc0229886e672123ef76313e20695a5)), closes [#110](https://github.com/ExtremeFiretop/Reqestra/issues/110) [#108](https://github.com/ExtremeFiretop/Reqestra/issues/108)



## [4.75.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.75.0...v4.75.1) (2026-11-30)


### Bug Fixes

* Create personal requests for request-independent profile searches ([#63](https://github.com/ExtremeFiretop/Reqestra/issues/63)) ([c590f02](https://github.com/ExtremeFiretop/Reqestra/commit/c590f02f940d157e11f69e2f65ed9d388f9f52ba))



# [4.75.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.74.2...v4.75.0) (2026-11-30)


### Features

* Enable media-level profile search without existing requests ([#63](https://github.com/ExtremeFiretop/Reqestra/issues/63)) ([9b2aac0](https://github.com/ExtremeFiretop/Reqestra/commit/9b2aac06398b83e93b362fad48b976e49f4811f0))



## [4.74.2](https://github.com/ExtremeFiretop/Reqestra/compare/v4.74.1...v4.74.2) (2026-11-30)


### Bug Fixes

* Correct profile retry permissions for Admin, PowerUser and cross-user requests ([#63](https://github.com/ExtremeFiretop/Reqestra/issues/63)) ([127a6ac](https://github.com/ExtremeFiretop/Reqestra/commit/127a6acf141585b921641a8356fbea841ee978a5))



## [4.74.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.74.0...v4.74.1) (2026-11-29)


### Bug Fixes

* **updater:** test release ([a22253a](https://github.com/ExtremeFiretop/Reqestra/commit/a22253ae3ee101b8652d509d3714f45a68440680))



# [4.74.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.73.1...v4.74.0) (2026-11-29)


### Bug Fixes

* **updater-ui:** normalize version prefixes and space update actions ([1aa9278](https://github.com/ExtremeFiretop/Reqestra/commit/1aa9278e97a1a84fb31e315be0fba1024ba5ee1e))
* **updater:** repair cross-platform CI for transactional updates ([baeaa93](https://github.com/ExtremeFiretop/Reqestra/commit/baeaa93a23bfc0ac0d3b32188feb2e8050f6bb98))


### Features

* **updater:** add verified backup rollback and cross-platform health gates ([2729840](https://github.com/ExtremeFiretop/Reqestra/commit/2729840b11ab9b8c938139c4b5458299319e0e79))



## [4.73.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.73.0...v4.73.1) (2026-11-29)


### Bug Fixes

* **updater:** validate NSSM detached updater with test release ([908d4de](https://github.com/ExtremeFiretop/Reqestra/commit/908d4de880b6bf9460d5e65cc7b71de09c50a3f0))



# [4.73.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.7...v4.73.0) (2026-11-29)


### Features

* **updater:** add administrator manual install action to update settings ([9c723fe](https://github.com/ExtremeFiretop/Reqestra/commit/9c723fe7de72c5c9eb5274360826b52c855f73eb)), closes [#106](https://github.com/ExtremeFiretop/Reqestra/issues/106)



## [4.72.7](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.6...v4.72.7) (2026-11-29)


### Bug Fixes

* **updater:** validate NSSM detached updater with test release ([b586680](https://github.com/ExtremeFiretop/Reqestra/commit/b5866809f53165a5bb47a26497267c7f443a961f))



## [4.72.6](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.5...v4.72.6) (2026-11-29)


### Bug Fixes

* **ci:** rotate release versioning concurrency group ([a6f3ea2](https://github.com/ExtremeFiretop/Reqestra/commit/a6f3ea2eca503d1338e620d100acba9c048f40ca))
* **updater:** prevent NSSM from terminating the Windows service updater ([6559b7f](https://github.com/ExtremeFiretop/Reqestra/commit/6559b7fa49176e5d7b95265657e2b8234e275a9e)), closes [#106](https://github.com/ExtremeFiretop/Reqestra/issues/106)



## [4.72.5](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.4...v4.72.5) (2026-11-29)



## [4.72.4](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.3...v4.72.4) (2026-11-29)


### Bug Fixes

* **ci:** replace .NET 5 release versioning with SDK 10 properties ([5097061](https://github.com/ExtremeFiretop/Reqestra/commit/50970619e084c1c741872aa3761f8d259cc697ce)), closes [#109](https://github.com/ExtremeFiretop/Reqestra/issues/109)



## [4.72.3](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.2...v4.72.3) (2026-11-29)


### Bug Fixes

* **deps:** align Reqestra web dependencies with .NET 10 ([0107d7f](https://github.com/ExtremeFiretop/Reqestra/commit/0107d7f880063cc8c12d9512817f42cf7c37d6a8)), closes [#107](https://github.com/ExtremeFiretop/Reqestra/issues/107)



## [4.72.2](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.1...v4.72.2) (2026-11-29)



## [4.72.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.72.0...v4.72.1) (2026-11-28)



# [4.72.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.7...v4.72.0) (2026-11-28)


### Features

* upgrade Reqestra and updater to .NET 10 ([2a92968](https://github.com/ExtremeFiretop/Reqestra/commit/2a929687752ec8c57437759ada56e0d6b1a3ea2a))



## [4.71.7](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.6...v4.71.7) (2026-11-28)


### Bug Fixes

* **ci:** upgrade Cypress for Chrome 158 compatibility ([a215ead](https://github.com/ExtremeFiretop/Reqestra/commit/a215eadac74ae5d37b679c3067566ea31cb94c1a))



## [4.71.6](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.5...v4.71.6) (2026-11-28)


### Bug Fixes

* **api:** stop retrying cancelled cache-backed requests ([350f6b7](https://github.com/ExtremeFiretop/Reqestra/commit/350f6b7155980f4a8c1dea55fef486e3080ff406)), closes [#102](https://github.com/ExtremeFiretop/Reqestra/issues/102)



## [4.71.5](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.4...v4.71.5) (2026-11-22)



## [4.71.4](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.3...v4.71.4) (2026-11-22)



## [4.71.3](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.2...v4.71.3) (2026-11-22)



## [4.71.2](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.1...v4.71.2) (2026-11-22)


### Bug Fixes

* **database:** prevent MySQL email-preferences migration startup crash ([bccc978](https://github.com/ExtremeFiretop/Reqestra/commit/bccc978f5641a4868a303e4fce9f5aee98875f27))



## [4.71.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.71.0...v4.71.1) (2026-11-22)



# [4.71.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.9...v4.71.0) (2026-11-22)


### Features

* **notifications:** add per-user email event subscriptions ([8513e4d](https://github.com/ExtremeFiretop/Reqestra/commit/8513e4de72c8c390fed2c82cf8c75b64c7db25d0))



## [4.70.9](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.8...v4.70.9) (2026-11-11)


### Bug Fixes

* **requests:** apply hide-requests filter to single movie lookup ([40f2f31](https://github.com/ExtremeFiretop/Reqestra/commit/40f2f3152e73a820bb30ff1ca2d24b8dbe4418c9))
* **users:** exclude access tokens from JSON serialization ([a53238f](https://github.com/ExtremeFiretop/Reqestra/commit/a53238fdd610942311e7a82c6b68f0d75e47b9b6))



## [4.70.8](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.7...v4.70.8) (2026-11-11)


### Bug Fixes

* **api:** secure TMDB transport and sanitize updater errors ([fbe56ee](https://github.com/ExtremeFiretop/Reqestra/commit/fbe56eec4b4f3672158e83863c231d4b2222e396))



## [4.70.7](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.6...v4.70.7) (2026-10-23)


### Bug Fixes

* **tv:** handle missing TMDB season data ([6d1e856](https://github.com/ExtremeFiretop/Reqestra/commit/6d1e856be391ad49044802a2471639313e46646e))



## [4.70.6](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.5...v4.70.6) (2026-10-23)



## [4.70.5](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.4...v4.70.5) (2026-10-22)



## [4.70.4](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.3...v4.70.4) (2026-10-22)


### Bug Fixes

* **email:** use configured application name in email metadata ([d5306f8](https://github.com/ExtremeFiretop/Reqestra/commit/d5306f8e27f404f1998bca770b6e4221cb272d83)), closes [#89](https://github.com/ExtremeFiretop/Reqestra/issues/89)



## [4.70.3](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.2...v4.70.3) (2026-10-22)


### Bug Fixes

* **email:** brand notification footers as Reqestra ([deb9414](https://github.com/ExtremeFiretop/Reqestra/commit/deb9414ba7a90eb234732570f194d4629649d15c))
* **media:** preserve TV posters on details pages ([7c06a5f](https://github.com/ExtremeFiretop/Reqestra/commit/7c06a5f48aeef56f7b3aa343e111f2387cdcdafd))



## [4.70.2](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.1...v4.70.2) (2026-10-20)



## [4.70.1](https://github.com/ExtremeFiretop/Reqestra/compare/v4.70.0...v4.70.1) (2026-10-20)


### Bug Fixes

* **discover:** group optional personalized sections ([ebacb9e](https://github.com/ExtremeFiretop/Reqestra/commit/ebacb9ebbe250cf03fec1cc0166c8e3b7036259b))



# [4.70.0](https://github.com/ExtremeFiretop/Reqestra/compare/v4.69.5...v4.70.0) (2026-10-19)


### Features

* **discover:** add personalized recommendations ([aeafbe5](https://github.com/ExtremeFiretop/Reqestra/commit/aeafbe5d7343af7611371e362f666e57d994cc57))



