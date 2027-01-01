import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools/canvas"))
import gacha_layout as layout


class GachaLayoutTests(unittest.TestCase):
    def test_ticket(self):
        self.assertEqual(layout.inspect_title('★5×1명 확정 10연속 티켓 가챠')['status'], 'short_tail')
        self.assertEqual(layout.inspect_title('★5 1명 확정 10연속 티켓 가챠')['status'], 'ok')

    def test_reviewed(self):
        self.assertEqual({v[0] for v in layout.PLANS.values()},
                         set("500 6006 1202 6043 2163 1204 1205 6621 6622 3121 6628".split()))
        for s in layout.PLANS:
            check = layout.inspect_title(s)
            self.assertEqual(check['status'], 'planned', s)
            self.assertEqual(' '.join(check['display']), s)

    def test_no_risk_or_unknown(self):
        for suffix in ('픽업 가챠', '5스텝업 가챠'):
            check = layout.inspect_title('백은의 밤, 서로를 아끼는 인연 ' + suffix)
            for record in check['platforms'].values():
                self.assertEqual(record['estimated'][-1], suffix)
        self.assertEqual(layout.inspect_title("유료\n가챠")['status'], 'check_markup')
        self.assertEqual(layout.inspect_title("가챠🎁")['status'], 'unknown')

    def test_unrelated(self):
        self.assertEqual(layout.audit({'mItems': {}}), [])

    def test_display_rule_drift(self):
        data = {'slim_mGachaGroups': {'ml_name[]': {str(i): s for i, s in enumerate(layout.PLANS)}}}
        self.assertEqual(list(layout.check_bindings(data)), [])
        title = next(iter(layout.PLANS))
        data['slim_mGachaGroups']['ml_name[]']['0'] = '새 이름'
        self.assertEqual(list(layout.check_bindings(data)), ['title:' + layout.PLANS[title][0]])
        self.assertEqual(set(layout.check_bindings({'mActiveSkills': {'ml_description[]': {}}})),
                         {'skill:35092001', 'skill:35097001', 'skill:35095001', 'skill:21503001'})
