"""Static guard against the build-warning regressions fixed by this patch."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[2]


def source(path):
    return (ROOT / path).read_text(encoding="utf-8-sig")


class BuildWarningCleanupTests(unittest.TestCase):
    def test_dynamic_tv_dialog_not_in_standalone_imports(self):
        s = source("src/Ombi/ClientApp/src/app/media-cleanup/media-cleanup.component.ts")
        decorator_imports = s.split("    imports: [", 1)[1].split("    ]", 1)[0]
        self.assertNotIn("TvCleanupSelectionDialogComponent", decorator_imports)
        self.assertIn("this.dialog.open(TvCleanupSelectionDialogComponent", s)

    def test_arr_checker_fields_do_not_hide_inherited_fields(self):
        s = source("src/Ombi.Schedule/Jobs/ArrAvailabilityChecker.cs")
        self.assertIn("_arrRadarrSettings", s)
        self.assertIn("_arrSonarrSettings", s)
        self.assertNotIn("private readonly ISettingsService<RadarrSettings> _radarrSettings", s)
        self.assertNotIn("private readonly ISettingsService<SonarrSettings> _sonarrSettings", s)

    def test_authentication_test_scheme_no_longer_hides_handler_scheme(self):
        handler = source("src/Ombi.Api.IntegrationTests/Harness/TestAuthHandler.cs")
        factory = source("src/Ombi.Api.IntegrationTests/Harness/OmbiApiTestFactory.cs")
        self.assertIn('public const string TestScheme = "Test";', handler)
        self.assertNotIn('public const string Scheme =', handler)
        self.assertIn('TestAuthHandler.TestScheme', factory)
        self.assertNotIn('TestAuthHandler.Scheme', factory)


if __name__ == "__main__":
    unittest.main()
