"""Keep readiness resource checks strict while allowing Docker's next scheduled probe."""
import json
import unittest
from unittest.mock import patch

import verify_readiness as readiness


def inspected(health, running=True):
    return json.dumps([{'State': {'Running': running, 'Paused': False,
                                 'Health': {'Status': health}}}])


class ReadinessHealthTests(unittest.TestCase):
    def test_waits_for_next_healthy_probe(self):
        with patch.object(readiness.fixture, 'run', side_effect=[inspected('starting'), inspected('healthy')]) as run, \
                patch.object(readiness.time, 'sleep') as sleep:
            readiness.wait_for_database_health('synthetic-db')
            self.assertEqual(2, run.call_count)
            sleep.assert_called_once_with(.25)

    def test_persistent_unhealthy_state_still_fails(self):
        with patch.object(readiness.fixture, 'run', return_value=inspected('unhealthy')), \
                patch.object(readiness.time, 'monotonic', side_effect=[0, 1, 31]), \
                patch.object(readiness.time, 'sleep') as sleep:
            with self.assertRaisesRegex(RuntimeError, '30s'):
                readiness.wait_for_database_health('synthetic-db')
            sleep.assert_called_once_with(.25)

    def test_stopped_database_fails_without_retry(self):
        with patch.object(readiness.fixture, 'run', return_value=inspected('starting', running=False)), \
                patch.object(readiness.time, 'sleep') as sleep:
            with self.assertRaises(RuntimeError):
                readiness.wait_for_database_health('synthetic-db')
            sleep.assert_not_called()


if __name__ == '__main__':
    unittest.main()
