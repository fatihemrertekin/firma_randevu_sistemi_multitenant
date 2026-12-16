"""Image-only acceptance requires an independently versioned, same-schema safe baseline."""
import subprocess
import unittest
from unittest.mock import patch
import verify_update as acceptance


class UpdateBaselineTests(unittest.TestCase):
    def choose(self, history, schemas, allowed=True):
        with patch.object(acceptance.fixture, 'run', return_value='\n'.join(history)), \
             patch.object(acceptance.update, 'migrations', side_effect=lambda revision: schemas[revision]), \
             patch.object(acceptance.subprocess, 'run', return_value=subprocess.CompletedProcess([], 0 if allowed else 1)):
            return acceptance.compatible_baseline('current')

    def test_oldest_safe_same_schema_ancestor_is_selected(self):
        self.assertEqual('safe-oldest', self.choose(['safe-newer', 'safe-oldest', 'older-schema'],
            {'current':['a','b'], 'safe-newer':['a','b'], 'safe-oldest':['a','b'], 'older-schema':['a']}))

    def test_pull_request_merge_can_find_compatible_feature_parent_after_old_main_schema(self):
        self.assertEqual('feature',self.choose(['main-old','feature'],
            {'current':['a','b'],'main-old':['a'],'feature':['a','b']}))

    def test_different_schema_never_becomes_positive_rollback_baseline(self):
        with self.assertRaises(RuntimeError):
            self.choose(['older-schema'], {'current':['a','b'], 'older-schema':['a']})

    def test_missing_previous_revision_fails_closed(self):
        with self.assertRaises(RuntimeError):
            self.choose([], {'current':['a']})

    def test_revision_outside_security_ancestry_fails_closed(self):
        with self.assertRaises(RuntimeError):
            self.choose(['unsafe'], {'current':['a'], 'unsafe':['a']}, allowed=False)

    def test_original_security_floor_remains_usable_when_schema_matches(self):
        floor=acceptance.update.MINIMUM_REVISION
        self.assertEqual(floor,self.choose([floor], {'current':['a'],floor:['a']}))

    def test_first_cleanup_revision_uses_previous_schema_only_as_a_negative_case(self):
        previous=acceptance.PRE_SMS_CLEANUP_REVISION
        cleanup=acceptance.SMS_CLEANUP_MIGRATION
        schemas={previous:['a'], 'current':['a','b',cleanup]}
        with patch.object(acceptance,'compatible_baseline',side_effect=acceptance.NoCompatibleBaseline), \
             patch.object(acceptance.update,'migrations',side_effect=schemas.__getitem__), \
             patch.object(acceptance.fixture,'run') as ancestry:
            self.assertEqual((None,previous),acceptance.image_baselines('current'))
            ancestry.assert_called_once_with(['git','merge-base','--is-ancestor',previous,'current'])
            for unrelated in (['a','b'], ['b',cleanup]):
                schemas['current']=unrelated
                with self.assertRaises(RuntimeError):
                    acceptance.image_baselines('current')

    def test_first_staff_permissions_revision_requires_exact_previous_schema_for_negative_case(self):
        previous=acceptance.PRE_STAFF_PERMISSIONS_REVISION
        permissions=acceptance.STAFF_PERMISSIONS_MIGRATION
        schemas={previous:['a','b'], 'current':['a','b',permissions]}
        with patch.object(acceptance,'compatible_baseline',side_effect=acceptance.NoCompatibleBaseline), \
             patch.object(acceptance.update,'migrations',side_effect=schemas.__getitem__), \
             patch.object(acceptance.fixture,'run') as ancestry:
            self.assertEqual((None,previous),acceptance.image_baselines('current'))
            ancestry.assert_called_once_with(['git','merge-base','--is-ancestor',previous,'current'])
            for unrelated in (['a','b','unexpected',permissions], ['b',permissions]):
                schemas['current']=unrelated
                with self.assertRaises(RuntimeError):
                    acceptance.image_baselines('current')

    def test_booking_abuse_keeps_the_reviewed_previous_schema_as_a_negative_case(self):
        previous = acceptance.PRE_BOOKING_ABUSE_REVISION
        migration = acceptance.BOOKING_ABUSE_MIGRATION
        schemas = {previous: ['a', 'b'], 'current': ['a', 'b', migration]}
        with patch.object(acceptance, 'compatible_baseline', side_effect=[acceptance.NoCompatibleBaseline, 'same-schema']), \
             patch.object(acceptance.update, 'migrations', side_effect=schemas.__getitem__), \
             patch.object(acceptance.fixture, 'run') as ancestry:
            self.assertEqual((None, previous), acceptance.image_baselines('current'))
            self.assertEqual(('same-schema', previous), acceptance.image_baselines('current'))
            self.assertEqual(ancestry.call_count, 2)
            ancestry.assert_called_with(['git', 'merge-base', '--is-ancestor', previous, 'current'])
            schemas['current'] = ['a', 'unexpected', migration]
            with self.assertRaisesRegex(RuntimeError, 'doğrulanmış önceki şema'):
                acceptance.image_baselines('current')


class UpdateBuildArchiveTests(unittest.TestCase):
    required=['global.json','Directory.Build.props','deploy/Dockerfile','src/Server','src/Web',
        'assets/plates','docs/identity-email-licenses.txt','docs/navigation-licenses.txt']

    def test_archive_uses_only_existing_docker_inputs_and_optional_ignore_file(self):
        for paths in (self.required,['.dockerignore',*self.required]):
            with self.subTest(paths=paths), \
                 patch.object(acceptance.fixture,'run',return_value='\n'.join(paths)) as inventory, \
                 patch.object(acceptance.recovery,'binary',return_value=b'bounded archive') as archive:
                self.assertEqual(b'bounded archive',acceptance.build_archive('current'))
                inventory.assert_called_once_with(['git','ls-tree','--name-only','current','--','.dockerignore',*self.required])
                archive.assert_called_once_with(['git','archive','current','--',*paths])

    def test_missing_any_required_input_or_empty_inventory_fails_before_archive(self):
        for missing in self.required:
            with self.subTest(missing=missing), \
                 patch.object(acceptance.fixture,'run',return_value='\n'.join(p for p in self.required if p!=missing)), \
                 patch.object(acceptance.recovery,'binary') as archive:
                with self.assertRaises(RuntimeError):acceptance.build_archive('current')
                archive.assert_not_called()
        with patch.object(acceptance.fixture,'run',return_value=''),patch.object(acceptance.recovery,'binary') as archive:
            with self.assertRaises(RuntimeError):acceptance.build_archive('current')
            archive.assert_not_called()


if __name__=='__main__':
    unittest.main()
