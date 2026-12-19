using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class CompactFinishPresentationTests
    {
        [TestCase(320, 520)]
        [TestCase(320, 568)]
        [TestCase(390, 763)]
        [TestCase(430, 830)]
        public void PortraitSheetAndGutterLeaveSixtyPercentOfSafeStage(int width, int height)
        {
            Rect bounds = WallFinishSheetLayout.SheetBounds(new Vector2(width, height));
            Assert.That(bounds.yMax, Is.LessThanOrEqualTo(height * .40f + .001f));
            Assert.That(bounds.xMin, Is.GreaterThanOrEqualTo(0));
            Assert.That(bounds.xMax, Is.LessThanOrEqualTo(width));
            Assert.That(bounds.height, Is.GreaterThan(FinishTargetPanel.PreferredHeight + 100));
        }

        [TestCase(756, 320)]
        [TestCase(763, 354)]
        public void LandscapeSheetStaysInsideSafeAreaBesideInteractiveStage(int width, int height)
        {
            Rect bounds = WallFinishSheetLayout.SheetBounds(new Vector2(width, height));
            Assert.That(bounds.xMin, Is.GreaterThan(width * .50f));
            Assert.That(bounds.xMax, Is.LessThanOrEqualTo(width));
            Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(0));
            Assert.That(bounds.yMax, Is.LessThanOrEqualTo(height));
        }

        [UnityTest]
        public IEnumerator ManyTargetsStayInOneStripWithFixedVisibleCommitActions()
        {
            var host = new GameObject("Compact finish test", typeof(RectTransform));
            var rect = host.GetComponent<RectTransform>(); rect.sizeDelta = new(300, FinishTargetPanel.PreferredHeight);
            int whole = 0, applied = 0; string toggled = null;
            try
            {
                var panel = FinishTargetPanel.Attach(rect, TMP_Settings.defaultFontAsset, id => toggled = id,
                    () => whole++, () => applied++, null, null);
                var options = Enumerable.Range(1, 20).Select(i => new FinishTargetOption("room:" + i, "Living room · Wall " + i + " (room side)", i == 1));
                panel.SetSnapshot(new FinishTargetSnapshot("Living room", options, false, true));
                yield return null; Canvas.ForceUpdateCanvases();
                var strip = host.GetComponentInChildren<ScrollRect>();
                Assert.That(strip.horizontal && !strip.vertical, Is.True);
                Assert.That(strip.viewport.rect.height, Is.EqualTo(44));
                Assert.That(strip.content.rect.width, Is.GreaterThan(strip.viewport.rect.width));
                Assert.That(host.GetComponentsInChildren<TMP_Text>().Any(text => text.text.Contains("(selected)") || text.text.Contains("room side")), Is.False);
                var apply = host.GetComponentsInChildren<Button>().Single(button => button.name == "Finish Apply");
                Assert.That(apply.GetComponentInParent<ScrollRect>(), Is.Null, "Commit controls never scroll away with material choices or wall chips.");
                Assert.That(apply.GetComponent<RectTransform>().rect.height, Is.EqualTo(44));
                apply.onClick.Invoke(); Assert.That(applied, Is.EqualTo(1));
                host.GetComponentsInChildren<Button>().Single(button => button.name == "Finish whole room").onClick.Invoke();
                Assert.That(whole, Is.EqualTo(1));
                host.GetComponentsInChildren<Button>().Single(button => button.name == "Finish target room:20").onClick.Invoke();
                Assert.That(toggled, Is.EqualTo("room:20"));
                Assert.That(host.transform.Find("Finish targets").GetComponent<Image>(), Is.Null);
                Assert.That(host.GetComponentsInChildren<TMP_InputField>(), Is.Empty);
            }
            finally { Object.Destroy(host); }
        }
    }
}
