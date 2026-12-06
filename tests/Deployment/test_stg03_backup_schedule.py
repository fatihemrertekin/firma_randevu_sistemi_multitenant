"""Retain only complete, scoped daily FRBK01 backup sets."""

from datetime import date, timedelta
from pathlib import Path
import runpy
import unittest


SCHEDULE = runpy.run_path(str(Path(__file__).resolve().parents[2] / 'deploy/staging_backup_schedule.py'))
keep_dates = SCHEDULE['keep_dates']


class StagingBackupRetentionTests(unittest.TestCase):
    def test_recent_daily_and_weekly_dates_overlap_without_extra_copies(self):
        sunday = date(2026, 12, 6)
        sets = {sunday - timedelta(days=days) for days in range(35)}
        expected = {sunday - timedelta(days=days) for days in (*range(7), 7, 14, 21)}
        self.assertEqual(keep_dates(sets), expected)

    def test_missing_days_use_latest_successful_copy_of_each_week_across_year_boundary(self):
        samples = {date.fromisoformat(day) for day in (
            '2027-01-07', '2027-01-06', '2027-01-04', '2027-01-03', '2027-01-02', '2026-12-31',
            '2026-12-30', '2026-12-27', '2026-12-26', '2026-12-18', '2026-12-13')}
        expected = samples - {date(2026, 12, 26), date(2026, 12, 13)}
        self.assertEqual(keep_dates(samples), expected)


if __name__ == '__main__':
    unittest.main()
