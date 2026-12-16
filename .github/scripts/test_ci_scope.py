import unittest
import re
from unittest.mock import patch
import subprocess
import tempfile
from pathlib import Path

from ci_scope import PLAN, changed_paths, select_checks, select_staff_cls_check, select_webkit_checks


class ScopeTests(unittest.TestCase):
    def test_staff_cls_runs_only_for_affected_surfaces_and_dependencies(self):
        for file in ["tests/Web.E2E/staff-layout-stability.cjs", "tests/Web.E2E/package-lock.json",
                     "src/Web/src/features/appointments/AppointmentChoices.tsx", "src/Web/src/features/staff/StaffAccounts.module.css",
                     "src/Web/src/features/subscriptions/SubscriptionNotice.tsx", "src/Web/src/styles/tokens.css"]:
            self.assertTrue(select_staff_cls_check([file]), file)
        self.assertFalse(select_staff_cls_check(["docs/STATUS.md", "src/Web/src/features/services/Services.tsx"]))

    def test_fixture_acceptance_port_ranges_are_disjoint(self):
        workflow = (Path(__file__).resolve().parents[1] / 'workflows/ci.yml').read_text()
        commands = re.findall(r'python3 tests/Deployment/(verify_\w+)\.py --instance \S+ --ports (\d+) (\d+) (\d+)', workflow)
        self.assertEqual(len(commands), 7)
        used = {8080}
        for name, a, b, c in commands:
            ports = {int(a), int(b), int(c)}
            if name == 'verify_update':
                ports |= {p + offset for p in list(ports) for offset in (10, 20)}
            if name in ('verify_recovery', 'verify_hmac_recovery', 'verify_monitoring'):
                ports.add(int(a) + 3)
            if name == 'verify_operator_recovery':
                ports.add(int(c) + 1)
            self.assertFalse(used & ports, f'{name} reuses a fixture port: {sorted(used & ports)}')
            used |= ports

    def test_document_validator_rejects_broken_local_link(self):
        script = Path(__file__).with_name("Validate-Documentation.ps1").resolve()
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            subprocess.run(["git", "init", "-q", directory], check=True)
            document = root / "README.md"
            document.write_text("# Example\n\n[Working](README.md#example)\n", encoding="utf-8")
            subprocess.run(["git", "-C", directory, "add", "README.md"], check=True)
            command = ["pwsh", "-NoProfile", "-File", str(script), "-RepositoryRoot", directory]
            valid = subprocess.run(command, capture_output=True, text=True)
            self.assertEqual(valid.returncode, 0, valid.stderr)
            (root / 'preview.html').write_text('<html lang="tr"></html>', encoding='utf-8')
            document.write_text('[Preview](preview.html?screen=M00)\n', encoding='utf-8')
            valid_query = subprocess.run(command, capture_output=True, text=True)
            self.assertEqual(valid_query.returncode, 0, valid_query.stderr)
            document.write_text('[Broken](missing.html?screen=M00)\n', encoding='utf-8')
            broken_query = subprocess.run(command, capture_output=True, text=True)
            self.assertNotEqual(broken_query.returncode, 0)
            (root / ".gitignore").write_text(".impeccable/mocks/\n.local/\n", encoding="utf-8")
            document.write_text("[Local design](.impeccable/mocks/draft.md)\n", encoding="utf-8")
            local_design = subprocess.run(command, capture_output=True, text=True)
            self.assertEqual(local_design.returncode, 0, local_design.stderr)
            document.write_text("[Missing ordinary ignored file](.local/missing.md)\n", encoding="utf-8")
            self.assertNotEqual(subprocess.run(command, capture_output=True).returncode, 0)
            document.write_text("[Broken](missing.md)\n", encoding="utf-8")
            invalid = subprocess.run(command, capture_output=True, text=True)
            self.assertNotEqual(invalid.returncode, 0)
            tracked = root / ".impeccable/mocks/tracked.md"
            tracked.parent.mkdir(parents=True)
            tracked.write_text("# Kept\n", encoding="utf-8")
            subprocess.run(["git", "-C", directory, "add", "-f", str(tracked)], check=True)
            wrapper = root / "ci.ps1"
            wrapper.write_text(
                "param([string]$Validator, [string]$Root)\n"
                "$ErrorActionPreference = 'Stop'\n"
                "& $Validator -RepositoryRoot $Root\n"
                "if (Test-Path variable:LASTEXITCODE) { exit $LASTEXITCODE }\n",
                encoding="utf-8")
            ci_command = ["pwsh", "-NoProfile", "-File", str(wrapper),
                          "-Validator", str(script), "-Root", directory]
            document.write_text("[Local](.impeccable/mocks/draft.md)\n"
                                "[Tracked](.impeccable/mocks/tracked.md#kept)\n", encoding="utf-8")
            valid_ci = subprocess.run(ci_command, capture_output=True, text=True)
            self.assertEqual(valid_ci.returncode, 0, valid_ci.stdout + valid_ci.stderr)
            document.write_text("[Broken heading](.impeccable/mocks/tracked.md#missing)\n", encoding="utf-8")
            self.assertNotEqual(subprocess.run(ci_command, capture_output=True).returncode, 0)

    def plan(self, files, web=None, server=None, compose=False):
        return dict(files=files, web=web or [], server=server or [], compose=compose,
                    reason="Affected callers and relevant regressions reviewed for this change.")

    def test_ci_and_document_changes_do_not_run_application_tests(self):
        result = select_checks(["README.md", "docs/STATUS.md", ".github/workflows/ci.yml",
                                ".github/workflows/release-sql.yml"], {})
        self.assertEqual(result, dict(web=False, server=False, compose=False))

    def test_webkit_scopes_select_independent_suites(self):
        for path, hours, services in [
            ("src/Web/src/features/services/Services.module.css", False, True),
            ("src/Web/src/components/Pagination.tsx", False, True),
            ("src/Web/src/components/Pagination.module.css", False, True),
            ("src/Web/src/features/audit/AuditLog.tsx", False, True),
            ("src/Web/src/styles/tokens.css", False, True),
            ("tests/Web.E2E/services-pagination-webkit.cjs", False, True),
            ("src/Web/src/components/WeeklyHoursEditor.module.css", True, False),
            ("tests/Web.E2E/weekly-hours-webkit.cjs", True, False),
            ("tests/Web.E2E/package-lock.json", True, True),
            ("tests/Web.E2E/package.json", True, True),
            ("src/Web/src/features/staff/AccessManagement.tsx", False, False),
            ("src/Web/src/features/services-extra/example.tsx", False, False),
            (".github/workflows/ci.yml", False, False),
        ]:
            with self.subTest(path=path):
                self.assertEqual(select_webkit_checks([path]), dict(webkit_hours=hours, webkit_services=services))
        self.assertEqual(select_webkit_checks([]), dict(webkit_hours=False, webkit_services=False))
        self.assertEqual(select_webkit_checks(["src/Web/src/components/Pagination.tsx",
                                               "src/Web/src/components/WeeklyHoursEditor.tsx"]),
                         dict(webkit_hours=True, webkit_services=True))

    def test_web_server_and_deployment_are_independent(self):
        web = ["src/features/services/Services.test.tsx"]
        server = ["Server.Tests.WhatsAppReminderTests"]
        for files, kwargs, expected in [
            (["src/Web/src/features/services/Services.tsx"], dict(web=web), (True, False, False)),
            (["src/Server/Features/Scheduling/AppointmentReminders.cs"], dict(server=server), (False, True, False)),
            (["deploy/compose.local.yaml"], dict(compose=True), (False, False, True)),
            (["src/Web/package-lock.json", "src/Server/Program.cs"], dict(web=web, server=server), (True, True, False)),
        ]:
            with self.subTest(files=files):
                result = select_checks(files + [PLAN], self.plan(files, **kwargs))
                self.assertEqual(tuple(result.values()), expected)

    def test_missing_stale_empty_or_unknown_plan_is_rejected(self):
        files = ["src/Server/Program.cs"]
        for paths, plan in [
            (files, self.plan(files)),
            (files + [PLAN], self.plan(["src/Server/Other.cs"])),
            (files + [PLAN], self.plan(files)),
            (files + [PLAN], self.plan(files, server=["Server.Tests.MissingTests"])),
            (["unknown.config", PLAN], self.plan(["unknown.config"])),
            (["src/Web/package.json", PLAN], self.plan(["src/Web/package.json"])),
            (["deploy/compose.local.yaml", PLAN], self.plan(["deploy/compose.local.yaml"])),
            (["src/Operator/OperatorProgram.cs", PLAN], self.plan(["src/Operator/OperatorProgram.cs"], web=["src/app/api.test.tsx"])),
        ]:
            with self.subTest(plan=plan):
                with self.assertRaises(ValueError):
                    select_checks(paths, plan)

    def test_changed_tests_cannot_be_omitted_or_replaced_with_wildcards(self):
        for files, plan in [
            (["tests/Server.Tests/WhatsAppReminderTests.cs"],
             dict(server=["Server.Tests.HealthEndpointsTests"])),
            (["src/Web/src/features/services/Services.test.tsx"],
             dict(web=["src/features/public-booking/PublicBooking.test.tsx"])),
            (["src/Server/Program.cs"], dict(server=["*"])),
            (["src/Web/src/App.tsx"], dict(web=["*"])),
        ]:
            with self.subTest(plan=plan):
                with self.assertRaises(ValueError):
                    select_checks(files + [PLAN], self.plan(files, **plan))

    def test_missing_or_unknown_range_blocks_instead_of_running_everything(self):
        for base, head, event in [("0" * 40, "b" * 40, "push"),
                                  ("", "b" * 40, "push"),
                                  ("a" * 40, "b" * 40, "other")]:
            with self.assertRaises(ValueError):
                changed_paths(base, head, event)
        with patch("ci_scope.subprocess.check_output", side_effect=subprocess.CalledProcessError(1, "git")):
            with self.assertRaises(subprocess.CalledProcessError):
                changed_paths("a" * 40, "b" * 40, "push")

    def test_event_ranges_and_rename_safety(self):
        for event, separator in [("push", ".."), ("pull_request", "...")]:
            with patch("ci_scope.subprocess.check_output", return_value=b"docs/STATUS.md\0") as git:
                self.assertEqual(changed_paths("a" * 40, "b" * 40, event), ["docs/STATUS.md"])
                self.assertIn("--no-renames", git.call_args.args[0])
                self.assertIn("a" * 40 + separator + "b" * 40, git.call_args.args[0])
        with patch("ci_scope.subprocess.check_output", return_value=b"README.md\0src/tool.py\0"):
            with self.assertRaises(ValueError):
                select_checks(changed_paths("a" * 40, "b" * 40, "push"), {})


if __name__ == "__main__":
    unittest.main()
