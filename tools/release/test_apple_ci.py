#!/usr/bin/env python3
"""验证 Apple 门禁的执行范围判定与移动端任务配置。"""

import os
import re
import subprocess
import tempfile
import textwrap
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ROOT / ".github/workflows/apple-build.yml"


class AppleCIWorkflowTests(unittest.TestCase):
    def run_scope_detection(self, *, event_name="push", dispatch_scope="all", changed_files=None, base_exists=True):
        source = WORKFLOW.read_text()
        step = source.split("      - name: 根据改动路径判定执行范围\n", 1)[1].split("\n  apple-macos:", 1)[0]
        script = textwrap.dedent(step.split("        run: |\n", 1)[1])
        stub = textwrap.dedent(f'''\
            git() {{
              if [[ "$1" == "cat-file" ]]; then
                return {0 if base_exists else 1}
              fi
              if [[ "$1" == "diff" ]]; then
                printf "%s\\n" "$SYNTHETIC_CHANGED_FILES"
                return 0
              fi
              return 90
            }}
        ''')
        with tempfile.TemporaryDirectory(prefix="lanstash-ci-scope-") as directory:
            output_file = Path(directory) / "github_output"
            output_file.touch()
            env = dict(
                os.environ,
                EVENT_NAME=event_name,
                DISPATCH_SCOPE=dispatch_scope,
                PR_BASE_SHA="a" * 40 if event_name == "pull_request" else "",
                PUSH_BEFORE_SHA="b" * 40 if event_name == "push" else "",
                HEAD_SHA="c" * 40,
                GITHUB_OUTPUT=str(output_file),
                SYNTHETIC_CHANGED_FILES="\n".join(changed_files or []),
            )
            result = subprocess.run(["bash", "-euo", "pipefail", "-c", stub + script], env=env, capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            return dict(line.split("=", 1) for line in output_file.read_text().splitlines() if "=" in line)

    def test_scope_routing_isolates_macos_and_mobile_and_runs_both_for_shared_changes(self):
        cases = [
            ({"changed_files": ["apple/Apps/DsmMac/Sources/App.swift"]}, ("true", "false")),
            ({"changed_files": ["tools/release/verify_macos_distribution.sh"]}, ("true", "false")),
            ({"changed_files": ["apple/Apps/DsmMobile/Sources/App/DsmMobileApp.swift"]}, ("false", "true")),
            ({"changed_files": ["apple/Packages/DsmNetwork/Sources/DsmApiClient.swift"]}, ("true", "true")),
            ({"changed_files": [".github/actions/setup-apple-toolchain/action.yml"]}, ("true", "true")),
            ({"changed_files": ["apple/Apps/DsmMac/Sources/App.swift"], "base_exists": False}, ("true", "true")),
            ({"event_name": "schedule"}, ("true", "true")),
            ({"event_name": "workflow_dispatch", "dispatch_scope": "macos"}, ("true", "false")),
            ({"event_name": "workflow_dispatch", "dispatch_scope": "mobile"}, ("false", "true")),
        ]
        for arguments, (macos, mobile) in cases:
            with self.subTest(**{key: str(value) for key, value in arguments.items()}):
                self.assertEqual(self.run_scope_detection(**arguments), {"run_macos": macos, "run_mobile": mobile})

    def test_mobile_job_runs_every_test_on_iphone_and_ipad(self):
        source = WORKFLOW.read_text()
        job = source.split("\n  apple-mobile:\n", 1)[1].split("\n  test-and-build:\n", 1)[0]
        self.assertEqual(re.findall(r"- family: (\S+)", job), ["iPhone", "iPad"])
        self.assertIn("xcodebuild test \\", job)
        # 不按名称挑选测试，新增的单元与界面测试自动纳入门禁。
        self.assertNotIn("-only-testing", job)
        self.assertNotIn("-skip-testing", job)
        self.assertIn("needs: [scope, apple-macos, apple-mobile]", source)


if __name__ == "__main__":
    unittest.main()
