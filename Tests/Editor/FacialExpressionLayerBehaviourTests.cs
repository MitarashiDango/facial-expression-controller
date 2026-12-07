using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MitarashiDango.FacialExpressionController.Editor.Builders;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace MitarashiDango.FacialExpressionController.Editor.Tests
{
    public sealed class FacialExpressionLayerBehaviourTests
    {
        private const float Dt = 1f / 60f;

        // ブレンドシェイプで顔を調整したアバターを想定し、シーン上の値を 0 以外にする
        private const float SceneX = 30f;
        private const float SceneY = 0f;
        private const float NonZeroSceneY = 20f;
        private const float ExpressionValue = 100f;
        private const float ToggleX = 70f;
        private const float TransitionDuration = 0.1f;
        private const float ReleaseDelay = 0.2f;
        private const float WeightTolerance = 0.01f;
        private const string BlendParameter = "FecTestBlend";
        private const string BlendParameterY = "FecTestBlendY";
        private const string DefaultLayerName = "FEC_DEFAULT_FACIAL_EXPRESSION";
        private const int ExpressionA = 1;
        private const int ExpressionB = 2;
        private const int CrossFadeFrames = 12;
        private const int ReleaseFrames = 30;

        private readonly List<Object> _temporaryObjects = new List<Object>();
        private readonly List<AnimatorController> _controllers = new List<AnimatorController>();

        [TearDown]
        public void TearDown()
        {
            for (var i = _temporaryObjects.Count - 1; i >= 0; i--)
            {
                if (_temporaryObjects[i] != null)
                {
                    Object.DestroyImmediate(_temporaryObjects[i]);
                }
            }

            _temporaryObjects.Clear();

            foreach (var controller in _controllers)
            {
                if (controller == null)
                {
                    continue;
                }

                foreach (var dependency in EditorUtility.CollectDependencies(new Object[] { controller }))
                {
                    if (dependency != null && !EditorUtility.IsPersistent(dependency))
                    {
                        Object.DestroyImmediate(dependency);
                    }
                }
            }

            _controllers.Clear();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SparseClipsWithoutDefaultSettings_ReturnToSceneValuesOnEveryPath(bool writeDefaults)
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var animator = BuildAnimator(avatar, writeDefaults);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertWeights(avatar, SceneX, SceneY, "Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Neutral -> A");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionB, CrossFadeFrames);
            AssertWeights(avatar, SceneX, ExpressionValue, "A -> B");

            Step(animator, FacialExpressionModeType.Neutral, 0, CrossFadeFrames);
            AssertWeights(avatar, SceneX, SceneY, "B -> Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Neutral -> A (2)");

            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "A -> Inactive");
            AssertDefaultLayerState(animator, "Default Face Inactive");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionB, CrossFadeFrames);
            AssertWeights(avatar, SceneX, ExpressionValue, "Inactive -> B");

            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "B -> Inactive");
            AssertDefaultLayerState(animator, "Default Face Inactive");
        }

        [Test]
        public void InactiveDuringCrossFade_ReturnsToSceneValues()
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var animator = BuildAnimator(avatar, false);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, 3);
            AssertInCrossFade(avatar.Body.GetBlendShapeWeight(0), SceneX, ExpressionValue, "Neutral -> A (3 frames)");
            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "Neutral -> A (3 frames) -> Inactive");
            AssertDefaultLayerState(animator, "Default Face Inactive");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Inactive -> A");
            Step(animator, FacialExpressionModeType.Neutral, 0, 3);
            AssertInCrossFade(avatar.Body.GetBlendShapeWeight(0), ExpressionValue, SceneX, "A -> Neutral (3 frames)");
            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "A -> Neutral (3 frames) -> Inactive");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionB, 3);
            AssertInCrossFade(avatar.Body.GetBlendShapeWeight(1), SceneY, ExpressionValue, "A -> B (3 frames)");
            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "A -> B (3 frames) -> Inactive");
        }

        [Test]
        public void ReleaseDelay_AutoGeneratedClip()
        {
            var avatar = CreateAvatar(withDescriptor: true);
            avatar.Fec.generateDefaultFacialExpressionAnimation = true;
            SetSparseExpressions(avatar);

            var animator = BuildAnimator(avatar, false, out var defaultMotion);
            var generated = defaultMotion as AnimationClip;
            Assert.That(generated, Is.Not.Null);
            Assert.That(generated.name, Is.EqualTo("Default Facial Expression (Auto Generated)"));
            Assert.That(generated.length, Is.EqualTo(0f), "The auto-generated clip should have a single key per curve.");

            AssertReleaseDelay(animator, DefaultFacialExpressionLayerBuilder.GetReleaseDelay(TransitionDuration));
            AssertWeights(avatar, SceneX, SceneY, "After release");
        }

        [Test]
        public void ReleaseDelay_MultiKeyUserClip()
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var userDefault = Track(new AnimationClip { name = "User Default", frameRate = 60f });
            userDefault.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.X",
                new AnimationCurve(new Keyframe(0f, SceneX), new Keyframe(0.5f, SceneX), new Keyframe(1f, SceneX)));
            userDefault.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.Y",
                new AnimationCurve(new Keyframe(0f, SceneY), new Keyframe(1f, SceneY)));
            avatar.Fec.defaultFacialExpressionMotion = userDefault;

            var animator = BuildAnimator(avatar, false, out var defaultMotion);
            Assert.That(defaultMotion, Is.SameAs(userDefault));
            Assert.That(userDefault.length, Is.EqualTo(1f));

            AssertReleaseDelay(animator, DefaultFacialExpressionLayerBuilder.GetReleaseDelay(TransitionDuration));
            AssertWeights(avatar, SceneX, SceneY, "After release");
        }

        [TestCase(0f, ReleaseDelay)]
        [TestCase(1f, ReleaseDelay * 2f / 0.5f)]
        public void ReleaseDelay_BlendTree(float blendValue, float expectedDelay)
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var shortLeaf = CreateClip("Short Leaf", 0.5f, ("X", SceneX), ("Y", SceneY));
            var longLeaf = CreateClip("Long Leaf", 2f, ("X", SceneX), ("Y", SceneY));
            var tree = Track(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = BlendParameter,
                useAutomaticThresholds = false,
            });
            tree.AddChild(shortLeaf, 0f);
            tree.AddChild(longLeaf, 1f);
            avatar.Fec.defaultFacialExpressionMotion = tree;

            var animator = BuildAnimator(avatar, false, out _, addBlendParameter: true);
            animator.SetFloat(BlendParameter, blendValue);

            var releaseDelay = DefaultFacialExpressionLayerBuilder.GetReleaseDelay(TransitionDuration);
            Assert.That(expectedDelay, Is.GreaterThanOrEqualTo(releaseDelay));
            AssertReleaseDelay(animator, expectedDelay);
            AssertWeights(avatar, SceneX, SceneY, "After release");
        }

        [TestCase(4f, 0.1f)]
        [TestCase(2f, 0.5f)]
        [TestCase(0.5f, 0.1f)]
        [TestCase(-4f, 0.1f)]
        [TestCase(0f, 0.1f)]
        public void ReleaseDelay_BlendTreeLeafTimeScale(float timeScale, float transitionDuration)
        {
            var avatar = CreateAvatar();
            avatar.Fec.transitionDuration = transitionDuration;
            SetSparseExpressions(avatar);
            var tree = Track(new BlendTree
            {
                name = "User Default Tree",
                blendType = BlendTreeType.Simple1D,
                blendParameter = BlendParameter,
                useAutomaticThresholds = false,
            });
            tree.AddChild(CreateClip("Leaf", 1f, ("X", SceneX), ("Y", SceneY)), 0f);
            var children = tree.children;
            children[0].timeScale = timeScale;
            tree.children = children;
            avatar.Fec.defaultFacialExpressionMotion = tree;

            var animator = BuildAnimator(avatar, false, out _, addBlendParameter: true);
            var releaseDelay = DefaultFacialExpressionLayerBuilder.GetReleaseDelay(transitionDuration);
            var crossFadeFrames = Mathf.CeilToInt(transitionDuration / Dt) + 6;
            var releaseFrames = Mathf.CeilToInt(releaseDelay / Dt) + 6;

            var residues = new List<string>();
            for (var crossFadeStep = 2; crossFadeStep <= 4; crossFadeStep++)
            {
                Step(animator, FacialExpressionModeType.Neutral, 0, crossFadeFrames);
                AssertWeights(avatar, SceneX, SceneY, "Neutral");
                Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, crossFadeStep);
                AssertInCrossFade(avatar.Body.GetBlendShapeWeight(0), SceneX, ExpressionValue, $"Neutral -> A ({crossFadeStep} frames)");
                Step(animator, FacialExpressionModeType.Inactive, 0, releaseFrames);

                var actualX = avatar.Body.GetBlendShapeWeight(0);
                var actualY = avatar.Body.GetBlendShapeWeight(1);
                var stateName = GetDefaultLayerStateName(animator);
                var result = $"Neutral -> A ({crossFadeStep} frames) -> Inactive ({releaseFrames} frames): X={actualX.ToString("0.00", CultureInfo.InvariantCulture)} Y={actualY.ToString("0.00", CultureInfo.InvariantCulture)} state={stateName}";
                TestContext.WriteLine(result);
                if (Mathf.Abs(actualX - SceneX) > WeightTolerance || Mathf.Abs(actualY - SceneY) > WeightTolerance || stateName != "Default Face Inactive")
                {
                    residues.Add(result);
                }
            }

            Assert.That(residues, Is.Empty, "Values should return to the scene values after entering Inactive during a cross fade.");

            AssertReleaseDelay(animator, releaseDelay);
            AssertWeights(avatar, SceneX, SceneY, "After release");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, crossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Inactive -> A");
            Step(animator, FacialExpressionModeType.Inactive, 0, releaseFrames);
            AssertWeights(avatar, SceneX, SceneY, "A -> Inactive");
            AssertDefaultLayerState(animator, "Default Face Inactive");
        }

        [TestCase(1f, 0f, ReleaseDelay)]
        [TestCase(0f, 0f, ReleaseDelay * 4f / 1f)]
        [TestCase(0f, 1f, ReleaseDelay * 4f / 2f)]
        public void ReleaseDelay_2DBlendTreeLeafTimeScale(float x, float y, float expectedDelay)
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var tree = Track(new BlendTree
            {
                name = "User Default 2D Tree",
                blendType = BlendTreeType.FreeformCartesian2D,
                blendParameter = BlendParameter,
                blendParameterY = BlendParameterY,
                useAutomaticThresholds = false,
            });
            tree.AddChild(CreateClip("Leaf (0,0)", 1f, ("X", SceneX), ("Y", SceneY)), new Vector2(0f, 0f));
            tree.AddChild(CreateClip("Leaf (1,0)", 1f, ("X", SceneX), ("Y", SceneY)), new Vector2(1f, 0f));
            tree.AddChild(CreateClip("Leaf (0,1)", 1f, ("X", SceneX), ("Y", SceneY)), new Vector2(0f, 1f));
            var children = tree.children;
            children[0].timeScale = 1f;
            children[1].timeScale = 4f;
            children[2].timeScale = -2f;
            tree.children = children;
            avatar.Fec.defaultFacialExpressionMotion = tree;

            var animator = BuildAnimator(avatar, false, out _, addBlendParameter: true);
            animator.SetFloat(BlendParameter, x);
            animator.SetFloat(BlendParameterY, y);

            Assert.That(expectedDelay, Is.GreaterThanOrEqualTo(DefaultFacialExpressionLayerBuilder.GetReleaseDelay(TransitionDuration)));
            AssertReleaseDelay(animator, expectedDelay);
            AssertWeights(avatar, SceneX, SceneY, "After release");
        }

        // WD=false では、どのステートも値を書いていないブレンドシェイプであっても、SetBlendShapeWeight で設定した値を Animator が毎フレーム上書きする。
        // そのため「外から設定された値」は、スクリプトではなくデフォルトの表情レイヤーより下のレイヤーで再現する。
        [Test]
        public void DefaultFaceInactive_DoesNotOverwriteValuesFromOutside()
        {
            const float OutsideX = 55f;
            const float OutsideY = 20f;

            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var outsideClip = CreateClip("Outside", 1f, ("X", OutsideX), ("Y", OutsideY));
            var animator = BuildAnimator(avatar, false, out _, layerBelowDefaultClip: outsideClip);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertDefaultLayerState(animator, "Default Face Active");
            AssertWeights(avatar, SceneX, SceneY, "Neutral (default layer overrides the layer below)");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Neutral -> A");

            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertDefaultLayerState(animator, "Default Face Inactive");
            AssertWeights(avatar, OutsideX, OutsideY, "A -> Inactive");

            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertDefaultLayerState(animator, "Default Face Inactive");
            AssertWeights(avatar, OutsideX, OutsideY, "While inactive");

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertDefaultLayerState(animator, "Default Face Active");
            AssertWeights(avatar, SceneX, SceneY, "Inactive -> Neutral");
        }

        [Test]
        public void LayerBetweenDefaultAndApply_KeepsItsValueAfterExpression()
        {
            var avatar = CreateAvatar();
            SetSparseExpressions(avatar);
            var toggleClip = CreateClip("Toggle", 1f, ("X", ToggleX));
            var animator = BuildAnimator(avatar, false, out _, toggleClip: toggleClip);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertWeights(avatar, ToggleX, SceneY, "Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, ExpressionValue, SceneY, "Neutral -> A");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionB, CrossFadeFrames);
            AssertWeights(avatar, ToggleX, ExpressionValue, "A -> B");

            Step(animator, FacialExpressionModeType.Neutral, 0, CrossFadeFrames);
            AssertWeights(avatar, ToggleX, SceneY, "B -> Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, ToggleX, SceneY, "A -> Inactive");
        }

        [TestCase(true, SceneX, NonZeroSceneY)]
        [TestCase(false, 0f, 0f)]
        public void ZeroCurveRemoval_KeepsSceneValuesWhileExpressionsAreApplied(bool removeZeroBlendShapeCurves, float expectedXInExpressions, float expectedYInB)
        {
            var avatar = CreateAvatar();
            avatar.Body.SetBlendShapeWeight(1, NonZeroSceneY);
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            var group = Track(ScriptableObject.CreateInstance<FacialExpressionGroup>());
            group.facialExpressions = new List<FacialExpression>
            {
                new FacialExpression { facialExpressionName = "A", motion = CreateClip("A", 1f, ("X", 0f), ("Y", ExpressionValue)) },
                new FacialExpression { facialExpressionName = "B", motion = CreateClip("B", 1f, ("X", 0f), ("Y", 0f)) },
            };
            avatar.Fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
            var animator = BuildAnimator(avatar, false);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertWeights(avatar, SceneX, NonZeroSceneY, "Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, expectedXInExpressions, ExpressionValue, "Neutral -> A");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionB, CrossFadeFrames);
            AssertWeights(avatar, expectedXInExpressions, expectedYInB, "A -> B");

            Step(animator, FacialExpressionModeType.Neutral, 0, CrossFadeFrames);
            AssertWeights(avatar, SceneX, NonZeroSceneY, "B -> Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            Step(animator, FacialExpressionModeType.Inactive, 0, ReleaseFrames);
            AssertWeights(avatar, SceneX, NonZeroSceneY, "A -> Inactive");
            AssertDefaultLayerState(animator, "Default Face Inactive");
        }

        [TestCase(BlendTreeType.Simple1D, 0.5f, 0f, false, false)]
        [TestCase(BlendTreeType.Simple1D, 0.5f, 0f, false, true)]
        [TestCase(BlendTreeType.Simple1D, 0.5f, 0f, true, false)]
        [TestCase(BlendTreeType.Simple1D, 0.5f, 0f, true, true)]
        [TestCase(BlendTreeType.Direct, 1f, 0.5f, false, false)]
        [TestCase(BlendTreeType.Direct, 1f, 0.5f, false, true)]
        [TestCase(BlendTreeType.Direct, 1f, 0.5f, true, false)]
        [TestCase(BlendTreeType.Direct, 1f, 0.5f, true, true)]
        public void ZeroCurveRemoval_BlendTreeWithShapeThatOnlySomeClipsSetToZero_KeepsBlendedValue(
            BlendTreeType blendType,
            float blendValue,
            float blendValueY,
            bool writeDefaults,
            bool removeZeroBlendShapeCurves)
        {
            const float BlendedX = 50f;

            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            var tree = Track(new BlendTree
            {
                name = "Expression Tree",
                blendType = blendType,
                blendParameter = BlendParameter,
                useAutomaticThresholds = false,
            });
            tree.children = new[]
            {
                new ChildMotion { motion = CreateClip("Zero", 1f, ("X", 0f)), threshold = 0f, timeScale = 1f, directBlendParameter = BlendParameter },
                new ChildMotion { motion = CreateClip("Non-zero", 1f, ("X", ExpressionValue)), threshold = 1f, timeScale = 1f, directBlendParameter = BlendParameterY },
            };
            var group = Track(ScriptableObject.CreateInstance<FacialExpressionGroup>());
            group.facialExpressions = new List<FacialExpression>
            {
                new FacialExpression { facialExpressionName = "A", motion = tree },
            };
            avatar.Fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
            var animator = BuildAnimator(avatar, writeDefaults, out _, addBlendParameter: true);
            animator.SetFloat(BlendParameter, blendValue);
            animator.SetFloat(BlendParameterY, blendValueY);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertWeights(avatar, SceneX, SceneY, "Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, BlendedX, SceneY, "Neutral -> A");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ZeroCurveRemoval_DirectBlendTreeWithShapeThatEveryClipSetsToZero_KeepsBlendedValue(bool removeZeroBlendShapeCurves)
        {
            var avatar = CreateAvatar();
            avatar.Fec.removeZeroBlendShapeCurves = removeZeroBlendShapeCurves;
            var tree = Track(new BlendTree
            {
                name = "Expression Direct Tree",
                blendType = BlendTreeType.Direct,
            });
            tree.children = new[]
            {
                new ChildMotion { motion = CreateClip("Zero 1", 1f, ("X", 0f), ("Y", ExpressionValue)), timeScale = 1f, directBlendParameter = BlendParameter },
                new ChildMotion { motion = CreateClip("Zero 2", 1f, ("X", 0f)), timeScale = 1f, directBlendParameter = BlendParameterY },
            };
            var group = Track(ScriptableObject.CreateInstance<FacialExpressionGroup>());
            group.facialExpressions = new List<FacialExpression>
            {
                new FacialExpression { facialExpressionName = "A", motion = tree },
                new FacialExpression { facialExpressionName = "B", motion = CreateClip("B", 1f, ("X", ExpressionValue)) },
            };
            avatar.Fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
            var animator = BuildAnimator(avatar, false, out _, addBlendParameter: true);
            animator.SetFloat(BlendParameter, 1f);
            animator.SetFloat(BlendParameterY, 1f);

            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertWeights(avatar, SceneX, SceneY, "Neutral");

            Step(animator, FacialExpressionModeType.SelectedFacialExpressionInMenu, ExpressionA, CrossFadeFrames);
            AssertWeights(avatar, 0f, ExpressionValue, "Neutral -> A");
        }

        private sealed class TestAvatar
        {
            public GameObject Root;
            public SkinnedMeshRenderer Body;
            public FacialExpressionController Fec;
            public string WaitClipTargetPath;
        }

        private TestAvatar CreateAvatar(bool withDescriptor = false)
        {
            var root = Track(new GameObject("FecLayerBehaviourTestAvatar"));
            root.AddComponent<Animator>();
            if (withDescriptor)
            {
                root.AddComponent<VRCAvatarDescriptor>();
            }

            var bodyObject = new GameObject("Body");
            bodyObject.transform.SetParent(root.transform, false);
            var body = bodyObject.AddComponent<SkinnedMeshRenderer>();
            body.sharedMesh = Track(CreateMesh("X", "Y"));
            body.SetBlendShapeWeight(0, SceneX);
            body.SetBlendShapeWeight(1, SceneY);

            var internalRoot = new GameObject("__FEC_Internal");
            internalRoot.transform.SetParent(root.transform, false);
            var waitClipTarget = new GameObject("__FEC_WaitClipTarget");
            waitClipTarget.transform.SetParent(internalRoot.transform, false);

            var fecObject = new GameObject("FacialExpressionController");
            fecObject.transform.SetParent(root.transform, false);
            var fec = fecObject.AddComponent<FacialExpressionController>();
            fec.transitionDuration = TransitionDuration;
            fec.generateDefaultFacialExpressionAnimation = false;
            fec.defaultFacialExpressionMotion = null;
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset>();

            return new TestAvatar
            {
                Root = root,
                Body = body,
                Fec = fec,
                WaitClipTargetPath = MiscUtil.GetPathInHierarchy(waitClipTarget, root),
            };
        }

        private void SetSparseExpressions(TestAvatar avatar)
        {
            var group = Track(ScriptableObject.CreateInstance<FacialExpressionGroup>());
            group.facialExpressions = new List<FacialExpression>
            {
                new FacialExpression { facialExpressionName = "A", motion = CreateClip("A", 1f, ("X", ExpressionValue)) },
                new FacialExpression { facialExpressionName = "B", motion = CreateClip("B", 1f, ("Y", ExpressionValue)) },
            };
            avatar.Fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };
        }

        private Animator BuildAnimator(TestAvatar avatar, bool writeDefaults)
        {
            return BuildAnimator(avatar, writeDefaults, out _);
        }

        private Animator BuildAnimator(
            TestAvatar avatar,
            bool writeDefaults,
            out Motion defaultMotion,
            AnimationClip toggleClip = null,
            bool addBlendParameter = false,
            AnimationClip layerBelowDefaultClip = null)
        {
            var buildMotions = FacialExpressionBuildMotions.Create(avatar.Root, avatar.Fec);
            defaultMotion = buildMotions.DefaultMotion;
            Assert.That(defaultMotion, Is.Not.Null, "The default facial expression layer should be generated.");

            var blank = Track(new AnimationClip { name = "blank" });
            var controller = new AnimatorController
            {
                name = "FecLayerBehaviourTestController",
                parameters = new Parameters(avatar.Fec).CreateAnimatorControllerParameters(),
            };
            _controllers.Add(controller);
            if (addBlendParameter)
            {
                controller.AddParameter(BlendParameter, AnimatorControllerParameterType.Float);
                controller.AddParameter(BlendParameterY, AnimatorControllerParameterType.Float);
            }

            if (layerBelowDefaultClip != null)
            {
                controller.AddLayer(CreateSingleStateLayer("BELOW_DEFAULT", layerBelowDefaultClip));
            }

            controller.AddLayer(new DefaultFacialExpressionLayerBuilder(blank, avatar.Fec, defaultMotion, avatar.WaitClipTargetPath).Build());

            if (toggleClip != null)
            {
                controller.AddLayer(CreateSingleStateLayer("TOGGLE", toggleClip));
            }

            controller.AddLayer(new ApplyFacialExpressionLayerBuilder(blank, avatar.Fec, buildMotions).Build());

            foreach (var layer in controller.layers)
            {
                PrepareStates(layer.stateMachine, writeDefaults);
            }

            var animator = avatar.Root.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.runtimeAnimatorController = controller;
            animator.Rebind();
            animator.Update(0f);
            Assert.That(animator.isInitialized, Is.True);

            return animator;
        }

        private static AnimatorControllerLayer CreateSingleStateLayer(string name, AnimationClip clip)
        {
            var layer = new AnimatorControllerLayer
            {
                name = name,
                defaultWeight = 1f,
                stateMachine = new AnimatorStateMachine(),
            };
            layer.stateMachine.AddState("On").motion = clip;
            return layer;
        }

        private static void PrepareStates(AnimatorStateMachine stateMachine, bool writeDefaults)
        {
            foreach (var child in stateMachine.states)
            {
                child.state.behaviours = new StateMachineBehaviour[0];
                child.state.writeDefaultValues = writeDefaults;
            }

            foreach (var child in stateMachine.stateMachines)
            {
                PrepareStates(child.stateMachine, writeDefaults);
            }
        }

        private static void Step(Animator animator, int mode, int number, int frames)
        {
            animator.SetInteger(SyncParameters.FacialExpressionMode.name, mode);
            animator.SetInteger(SyncParameters.CurrentFacialExpressionNumber.name, number);
            for (var i = 0; i < frames; i++)
            {
                animator.Update(Dt);
            }
        }

        private static void AssertReleaseDelay(Animator animator, float expectedDelay)
        {
            Step(animator, FacialExpressionModeType.Neutral, 0, 4);
            AssertDefaultLayerState(animator, "Default Face Active");

            animator.SetInteger(SyncParameters.FacialExpressionMode.name, FacialExpressionModeType.Inactive);
            animator.SetInteger(SyncParameters.CurrentFacialExpressionNumber.name, 0);

            var frames = 0;
            var maxFrames = Mathf.CeilToInt(expectedDelay / Dt) + 60;
            var history = new List<string>();
            while (frames < maxFrames)
            {
                animator.Update(Dt);
                frames++;

                var stateName = GetDefaultLayerStateName(animator);
                history.Add(stateName);
                if (stateName == "Default Face Inactive")
                {
                    break;
                }

                Assert.That(stateName, Is.EqualTo("Default Face Releasing"), $"frame {frames}");
            }

            var elapsed = frames * Dt;
            var message = $"elapsed={elapsed.ToString("0.0000", CultureInfo.InvariantCulture)}s frames={frames} expected={expectedDelay.ToString("0.0000", CultureInfo.InvariantCulture)}s states={string.Join(",", history.Distinct())}";
            TestContext.WriteLine(message);
            Assert.That(history.LastOrDefault(), Is.EqualTo("Default Face Inactive"), message);

            // Active -> Releasing の遷移と exit time の判定に 1〜2 フレームかかるため、elapsed はその分だけ expectedDelay より長くなる
            Assert.That(elapsed, Is.InRange(expectedDelay - Dt * 0.5f, expectedDelay + Dt * 3f), message);
        }

        private static void AssertDefaultLayerState(Animator animator, string expectedStateName)
        {
            Assert.That(GetDefaultLayerStateName(animator), Is.EqualTo(expectedStateName));
        }

        private static string GetDefaultLayerStateName(Animator animator)
        {
            var layerIndex = animator.GetLayerIndex(DefaultLayerName);
            Assert.That(layerIndex, Is.GreaterThanOrEqualTo(0), "The default facial expression layer was not found.");

            var stateInfo = animator.GetCurrentAnimatorStateInfo(layerIndex);
            foreach (var name in new[] { "Initial State", "Default Face Inactive", "Default Face Active", "Default Face Releasing" })
            {
                if (stateInfo.IsName(name))
                {
                    return name;
                }
            }

            return "(unknown)";
        }

        private static void AssertWeights(TestAvatar avatar, float expectedX, float expectedY, string label)
        {
            var actualX = avatar.Body.GetBlendShapeWeight(0);
            var actualY = avatar.Body.GetBlendShapeWeight(1);
            var message = $"{label}: X={actualX.ToString("0.00", CultureInfo.InvariantCulture)} Y={actualY.ToString("0.00", CultureInfo.InvariantCulture)}";
            Assert.That(actualX, Is.EqualTo(expectedX).Within(WeightTolerance), message);
            Assert.That(actualY, Is.EqualTo(expectedY).Within(WeightTolerance), message);
        }

        private static void AssertInCrossFade(float actual, float from, float to, string label)
        {
            var min = Mathf.Min(from, to) + 1f;
            var max = Mathf.Max(from, to) - 1f;
            Assert.That(actual, Is.InRange(min, max), $"{label}: the test expects to be in the middle of a cross fade. value={actual}");
        }

        private AnimationClip CreateClip(string name, float length, params (string shape, float value)[] curves)
        {
            var clip = Track(new AnimationClip { name = name, frameRate = 60f });
            foreach (var (shape, value) in curves)
            {
                clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape." + shape, AnimationCurve.Constant(0f, length, value));
            }

            return clip;
        }

        private static Mesh CreateMesh(params string[] blendShapeNames)
        {
            var mesh = new Mesh
            {
                name = "FecLayerBehaviourTestMesh",
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                },
                triangles = new[] { 0, 1, 2 },
            };
            var deltaVertices = new[]
            {
                Vector3.forward,
                Vector3.forward,
                Vector3.forward,
            };
            var deltaNormals = new Vector3[3];
            var deltaTangents = new Vector3[3];
            foreach (var blendShapeName in blendShapeNames)
            {
                mesh.AddBlendShapeFrame(blendShapeName, 100f, deltaVertices, deltaNormals, deltaTangents);
            }

            return mesh;
        }

        private T Track<T>(T instance) where T : Object
        {
            _temporaryObjects.Add(instance);
            return instance;
        }
    }
}
