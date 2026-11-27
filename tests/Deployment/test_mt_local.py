"""Static contract for the MT-only Docker Desktop entry points."""
import json
import os
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[2]
PASSWORDS = dict.fromkeys((
    "MT_POSTGRES_PASSWORD", "MT_APP_DB_PASSWORD", "MT_OPERATOR_ADMIN_PASSWORD",
    "MT_OPERATOR_IDENTITY_PASSWORD", "MT_OPERATOR_TARGET_PASSWORD",
    "MT_PLATFORM_OPERATOR_PASSWORD", "MT_PLATFORM_ROUTER_PASSWORD",
), "a" * 64)


def config(path):
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith("COMPOSE_")}
    env.update({
        "HTTP_PROXY": "http://inherited.example.test:3128",
        "http_proxy": "http://inherited.example.test:3128",
        "HTTPS_PROXY": "http://inherited.example.test:3128",
        "https_proxy": "http://inherited.example.test:3128",
        "NO_PROXY": "*",
        "no_proxy": "*",
        "IdentityEmail__Mode": "Smtp",
        "WhatsApp__Enabled": "true",
        "ConnectionStrings__OperatorControl": "Host=inherited.example.test",
    })
    result = subprocess.run(
        ["docker", "compose", "--env-file", os.devnull, "-f", path, "config", "--format", "json"],
        cwd=ROOT, env={**env, **PASSWORDS}, capture_output=True, text=True, check=True, timeout=20,
    )
    return json.loads(result.stdout)


class MtComposeTests(unittest.TestCase):
    def test_local_app_and_auth_have_separate_resources_and_local_only_delivery(self):
        for path, project, db, port in (
            ("deploy/compose.local.yaml", "firma-randevu-mt-local", "firma_randevu_mt", "9080"),
            ("tests/Web.E2E/auth-v2-compose.yaml", "firma-randevu-mt-auth-v2-test", "auth_design", "9104"),
        ):
            with self.subTest(project=project):
                model = config(path)
                self.assertEqual(model["name"], project)
                app = model["services"]["app"]
                self.assertEqual(app["image"], "firma-randevu-mt:local")
                self.assertEqual(model["services"]["db"]["image"], "firma-randevu-mt-postgres:18.6-trixie")
                self.assertEqual(model["services"]["db"]["environment"]["POSTGRES_DB"], db)
                self.assertIn(f"Database={db};", app["environment"]["ConnectionStrings__AppDatabase"])
                self.assertEqual(app["environment"]["Auth__InstanceId"], project)
                self.assertEqual(app["environment"]["IdentityEmail__Mode"], "Local")
                self.assertEqual(app["environment"]["WhatsApp__Enabled"], "false")
                self.assertEqual(app["environment"]["WhatsApp__DispatchEnabled"], "false")
                self.assert_proxy_isolation(app["environment"])
                self.assertEqual([(p["host_ip"], p["published"], p["target"]) for p in app["ports"]],
                                 [("127.0.0.1", port, 8080)])
                for volume in model["volumes"].values():
                    self.assertTrue(volume["name"].startswith(project + "_"))
                    self.assertFalse(volume.get("external", False))
                self.assertEqual(model["networks"]["default"]["driver_opts"]
                                 ["com.docker.network.bridge.enable_ip_masquerade"], "false")
        local = config("deploy/compose.local.yaml")
        self.assertEqual(local["services"]["db"]["ports"][0]["published"], "56432")
        self.assertEqual(local["services"]["db"]["ports"][0]["host_ip"], "127.0.0.1")

    def test_operator_connects_to_only_mt_target_and_private_identity(self):
        model = config("deploy/compose.subscription-operator.yaml")
        self.assertEqual(model["name"], "firma-randevu-mt-operator")
        self.assertEqual(model["networks"]["subscription_db"]["name"], "firma-randevu-mt-local_default")
        self.assertNotIn("ports", model["services"]["identity-db"])
        operator = model["services"]["operator"]
        self.assertEqual(operator["image"], "firma-randevu-mt-operator:local")
        self.assertEqual((operator["ports"][0]["host_ip"], operator["ports"][0]["published"]),
                         ("127.0.0.1", "9092"))
        self.assertIn("Host=db;Port=5432;Database=firma_randevu_mt;",
                      operator["environment"]["ConnectionStrings__SubscriptionTarget"])
        self.assertIn("Host=identity-db;Port=5432;Database=firma_randevu_mt_operator;",
                      operator["environment"]["ConnectionStrings__OperatorIdentity"])
        self.assertIn("Host=db;Port=5432;Database=firma_randevu_mt_platform;Username=operator_control_user;",
                      operator["environment"]["ConnectionStrings__OperatorControl"])
        self.assertEqual(operator["environment"]["Operator__PlatformInstanceId"], "firma-randevu-mt-platform")
        self.assertFalse(any(key.startswith("Operator__Coolify") for key in operator["environment"]))
        self.assert_proxy_isolation(operator["environment"])

    def assert_proxy_isolation(self, environment):
        for name in ("HTTP_PROXY", "HTTPS_PROXY", "http_proxy", "https_proxy"):
            self.assertEqual(environment[name], "http://127.0.0.1:1")
        for name in ("NO_PROXY", "no_proxy"):
            self.assertEqual(environment[name], "localhost,127.0.0.1")

    def test_production_release_cli_rejects_before_any_remote_operation(self):
        import sys
        result = subprocess.run(
            [sys.executable, "deploy/production_release.py", "release", "--ci-run", "1",
             "--revision", "a" * 40, "--config", "unused.json"],
            cwd=ROOT, text=True, capture_output=True, timeout=10,
        )
        self.assertEqual(result.returncode, 2)
        self.assertIn("MT production release", result.stderr)


if __name__ == "__main__":
    unittest.main()
