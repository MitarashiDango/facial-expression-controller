using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace MitarashiDango.FacialExpressionController.Editor.Tests
{
    public sealed class FacialExpressionControllerBuildTests
    {
        private const string MainLayerName = "FEC_APPLY_FACIAL_EXPRESSION";
        private const string DefaultLayerName = "FEC_DEFAULT_FACIAL_EXPRESSION";

        private readonly List<Object> _temporaryObjects = new List<Object>();
        private readonly List<string> _assetPaths = new List<string>();
        private bool _avatarProcessed;

        [TearDown]
        public void TearDown()
        {
            for (var i = _temporaryObjects.Count - 1; i >= 0; i--)
            {
                // ビルドが一時アセットとして保存したメッシュやクリップは DestroyImmediate で破棄できないため、AvatarProcessor.CleanTemporaryAssets() に任せる
                if (_temporaryObjects[i] != null && !EditorUtility.IsPersistent(_temporaryObjects[i]))
                {
                    Object.DestroyImmediate(_temporaryObjects[i]);
                }
            }

            _temporaryObjects.Clear();

            for (var i = _assetPaths.Count - 1; i >= 0; i--)
            {
                AssetDatabase.DeleteAsset(_assetPaths[i]);
            }

            _assetPaths.Clear();

            if (_avatarProcessed)
            {
                _avatarProcessed = false;
                AvatarProcessor.CleanTemporaryAssets();
            }
        }

        [Test]
        public void CreateNDMFParameterConfigs_DeclaresDefaultValueForEveryParameter()
        {
            var configs = new Parameters().CreateNDMFParameterConfigs();

            Assert.That(configs.Any(config => config.defaultValue == 0f), Is.True);

            var undeclared = configs
                .Where(config => !config.HasDefaultValue)
                .Select(config => config.nameOrPrefix)
                .ToList();
            Assert.That(undeclared, Is.Empty);
        }

        // Modular Avatar 1.19.0 以降は、初期値が未指定のパラメーターについて、
        // Menu Item が使っていない値を Expression Parameters の初期値に書き込む。
        // FEC が宣言した初期値 (0 を含む) がビルド後も保たれることを確認する。
        [Test]
        public void Build_KeepsDeclaredDefaultValuesInExpressionParameters()
        {
            var avatarRoot = CreateAvatar(out var fec);
            fec.defaultLeftGesturePresetNumber = 1;
            fec.defaultRightGesturePresetNumber = 2;

            var expected = new Parameters(fec).CreateNDMFParameterConfigs()
                .ToDictionary(config => config.nameOrPrefix, config => config.defaultValue);
            Assert.That(expected[InternalParameters.GesturePriority.name], Is.EqualTo(0f));
            Assert.That(expected[InternalParameters.SelectedFacialExpressionInMenu.name], Is.EqualTo(0f));
            Assert.That(expected[InternalParameters.SelectedLeftGesturePreset.name], Is.EqualTo(0f));
            Assert.That(expected[InternalParameters.SelectedRightGesturePreset.name], Is.EqualTo(1f));

            _avatarProcessed = true;
            var errors = ErrorReport.CaptureErrors(() => AvatarProcessor.ProcessAvatar(avatarRoot));

            Assert.That(
                errors.Where(error => error.TheError.Severity >= ErrorSeverity.Error)
                    .Select(error => error.TheError.ToMessage()),
                Is.Empty);

            var descriptor = avatarRoot.GetComponent<VRCAvatarDescriptor>();

            // 値 0 を含むトグルがメニューに並ぶことが、初期値を書き換えられる条件。
            // メニューの構成が変わってこの条件を満たさなくなったら、このテストは意味を失う。
            Assert.That(
                CollectToggleValues(descriptor.expressionsMenu, InternalParameters.GesturePriority.name),
                Is.EquivalentTo(new[] { 0f, 1f, 2f, 3f }));

            var actual = descriptor.expressionParameters.parameters
                .Where(parameter => expected.ContainsKey(parameter.name))
                .ToDictionary(parameter => parameter.name, parameter => parameter.defaultValue);

            Assert.That(actual.Keys, Is.EquivalentTo(expected.Keys));

            var mismatches = expected
                .Where(pair => !Mathf.Approximately(actual[pair.Key], pair.Value))
                .Select(pair => $"{pair.Key}: expected {pair.Value}, actual {actual[pair.Key]}")
                .ToList();
            Assert.That(mismatches, Is.Empty);
        }

        [Test]
        public void Build_WithoutDefaultSettings_AddsDefaultFacialExpressionLayerWithReleasingState()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.facialExpressionGroups[0].facialExpressions[0].motion = CreateTemporaryClip("Expression A", ("X", 100f));
            fec.facialExpressionGroups[0].facialExpressions[1].motion = CreateTemporaryClip("Expression B", ("Y", 100f));

            ProcessAvatar(avatarRoot);

            var fx = GetFxController(avatarRoot);
            Assert.That(fx.layers.Select(layer => layer.name), Does.Contain(MainLayerName));

            var defaultLayers = fx.layers.Where(layer => layer.name == DefaultLayerName).ToList();
            Assert.That(defaultLayers.Count, Is.EqualTo(1));

            var states = defaultLayers[0].stateMachine.states
                .Select(child => child.state)
                .ToDictionary(state => state.name);
            Assert.That(states.Keys, Is.EquivalentTo(new[] { "Initial State", "Default Face Inactive", "Default Face Active", "Default Face Releasing" }));

            var active = states["Default Face Active"];
            var releasing = states["Default Face Releasing"];
            var inactive = states["Default Face Inactive"];
            Assert.That(active.transitions.Select(transition => transition.destinationState), Is.EqualTo(new[] { releasing }));
            Assert.That(releasing.transitions.Select(transition => transition.destinationState), Is.EquivalentTo(new[] { active, inactive }));
            Assert.That(releasing.transitions.Single(transition => transition.destinationState == inactive).hasExitTime, Is.True);

            var activeClip = active.motion as AnimationClip;
            Assert.That(activeClip, Is.Not.Null);
            Assert.That(GetBlendShapeValues(activeClip), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
                { "Body:Y", 0f },
            }));
        }

        [Test]
        public void Build_WithoutDefaultSettingsOrResetTargets_DoesNotAddDefaultFacialExpressionLayer()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.facialExpressionGroups[0].facialExpressions[0].motion = CreateTemporaryClip("Same As Scene", ("X", 30f), ("Y", 0f));

            ProcessAvatar(avatarRoot);

            var fx = GetFxController(avatarRoot);
            Assert.That(fx.layers.Select(layer => layer.name), Does.Contain(MainLayerName));
            Assert.That(fx.layers.Select(layer => layer.name), Does.Not.Contain(DefaultLayerName));
        }

        [Test]
        public void Build_UserDefaultMotionAsset_IsNotModified()
        {
            var folderPath = CreateTemporaryAssetFolder();
            var userDefaultPath = $"{folderPath}/UserDefault.anim";
            var userDefault = new AnimationClip { name = "User Default" };
            userDefault.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape.X", AnimationCurve.Constant(0f, 1f, 50f));
            AssetDatabase.CreateAsset(userDefault, userDefaultPath);
            AssetDatabase.SaveAssets();
            userDefault = AssetDatabase.LoadAssetAtPath<AnimationClip>(userDefaultPath);
            var fileBefore = File.ReadAllText(userDefaultPath);

            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.defaultFacialExpressionMotion = userDefault;
            fec.facialExpressionGroups[0].facialExpressions[0].motion = CreateTemporaryClip("Expression B", ("Y", 100f));

            ProcessAvatar(avatarRoot);

            var fx = GetFxController(avatarRoot);
            var defaultLayer = fx.layers.Single(layer => layer.name == DefaultLayerName);
            var activeClip = defaultLayer.stateMachine.states
                .Select(child => child.state)
                .Single(state => state.name == "Default Face Active")
                .motion as AnimationClip;
            Assert.That(activeClip, Is.Not.Null);
            Assert.That(GetBlendShapeValues(activeClip), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 50f },
                { "Body:Y", 0f },
            }));

            Assert.That(GetBlendShapeValues(userDefault), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 50f },
            }));
            Assert.That(EditorUtility.IsDirty(userDefault), Is.False);
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllText(userDefaultPath), Is.EqualTo(fileBefore));
        }

        [Test]
        public void Build_WithZeroCurveRemoval_ExpressionStatesUseMotionsWithoutZeroCurves()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.removeZeroBlendShapeCurves = true;
            var facialExpressions = fec.facialExpressionGroups[0].facialExpressions;
            facialExpressions[0].motion = CreateTemporaryClip("Removed", ("X", 0f), ("Y", 100f));
            facialExpressions[1].motion = CreateTemporaryClip("Kept", ("X", 0f), ("Y", 0f));
            facialExpressions[1].zeroCurveRemoval = ZeroCurveRemovalMode.Keep;

            var logs = new List<string>();
            void OnLogMessageReceived(string condition, string stackTrace, LogType type)
            {
                if (condition.StartsWith("[FacialExpressionController] Removed zero-value blend shape curves", System.StringComparison.Ordinal))
                {
                    logs.Add(condition);
                }
            }

            Application.logMessageReceived += OnLogMessageReceived;
            try
            {
                ProcessAvatar(avatarRoot);
            }
            finally
            {
                Application.logMessageReceived -= OnLogMessageReceived;
            }

            var fx = GetFxController(avatarRoot);
            var mainLayer = fx.layers.Single(layer => layer.name == MainLayerName);
            var selectedStates = CollectStates(mainLayer.stateMachine)
                .Where(state => state.name.StartsWith("Selected Facial Expression ("))
                .ToDictionary(state => state.name);

            Assert.That(GetBlendShapeValues((AnimationClip)selectedStates["Selected Facial Expression (1)"].motion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:Y", 100f },
            }));
            Assert.That(GetBlendShapeValues((AnimationClip)selectedStates["Selected Facial Expression (2)"].motion), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 0f },
                { "Body:Y", 0f },
            }));
            Assert.That(logs, Is.EqualTo(new[] { "[FacialExpressionController] Removed zero-value blend shape curves. Curves: 1, Clips: 1." }));
        }

        [Test]
        public void Build_GenerateDefaultWithFaceRenderer_DefaultClipUsesBlendShapesOfFaceRenderer()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.generateDefaultFacialExpressionAnimation = true;
            fec.faceRenderer = AddFaceRenderer(avatarRoot);

            ProcessAvatar(avatarRoot);

            Assert.That(GetBlendShapeValues(GetDefaultActiveClip(avatarRoot)), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Face:Smile", 40f },
            }));
        }

        [Test]
        public void Build_GenerateDefaultWithFaceRendererOutsideAvatar_WarnsAndContinuesWithoutDefaultFacialExpression()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            var otherAvatar = new GameObject("Other Avatar");
            _temporaryObjects.Add(otherAvatar);
            fec.generateDefaultFacialExpressionAnimation = true;
            fec.faceRenderer = AddFaceRenderer(otherAvatar);
            fec.facialExpressionGroups[0].facialExpressions[0].motion = CreateTemporaryClip("Expression A", ("X", 100f));

            var warnings = CaptureFacialExpressionControllerWarnings(() => ProcessAvatar(avatarRoot));

            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] Failed to auto-generate facial expression animation: 対象 Skinned Mesh Renderer は選択中アバター配下のものを指定してください。",
                "[FacialExpressionController] Failed to auto-generate the default facial expression animation. Continuing without a default facial expression: blend shapes that facial expressions change are reset to their values in the scene instead.",
            }));
            Assert.That(GetBlendShapeValues(GetDefaultActiveClip(avatarRoot)), Is.EquivalentTo(new Dictionary<string, float>
            {
                { "Body:X", 30f },
            }));
        }

#if FEC_VRCSDK_3_10_6_OR_NEWER
        [Test]
        public void Build_WithFaceTrackingWeights_FxStatesKeepBehaviours()
        {
            var avatarRoot = CreateAvatarWithFaceTrackingWeights();

            var warnings = CaptureFacialExpressionControllerWarnings(() => ProcessAvatar(avatarRoot));

            var mainLayer = GetFxController(avatarRoot).layers.Single(layer => layer.name == MainLayerName);
            var states = CollectStates(mainLayer.stateMachine).ToList();
            Assert.That(states.Select(DescribeFaceTrackingWeights), Has.None.Empty);
            Assert.That(DescribeFaceTrackingWeights(states.Single(state => state.name == "Neutral")), Is.EqualTo("Mouth=1"));
            Assert.That(DescribeFaceTrackingWeights(states.Single(state => state.name == "Selected Facial Expression (1)")), Is.EqualTo("Mouth=0"));
            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] Face tracking is disabled in the avatar descriptor. The weights of the controlled blendshapes sets are set, but they have no effect while face tracking is disabled.",
                "[FacialExpressionController] The following controlled blendshapes sets are not defined in the face tracking settings of the avatar descriptor. Their weights are set anyway: Mouth",
            }));
        }

        private static string DescribeFaceTrackingWeights(AnimatorState state)
        {
            return string.Join(", ", state.behaviours
                .OfType<VRCAnimatorFaceTrackingBlendshapesSet>()
                .SelectMany(behaviour => behaviour.blendSets)
                .Select(blendSet => $"{blendSet.blendshapesSetName}={blendSet.weight.ToString(CultureInfo.InvariantCulture)}"));
        }
#else
        [Test]
        public void Build_WithFaceTrackingWeightsOnOlderSdk_WarnsOnceAndAddsNoBehaviours()
        {
            var avatarRoot = CreateAvatarWithFaceTrackingWeights();

            var warnings = CaptureFacialExpressionControllerWarnings(() => ProcessAvatar(avatarRoot));

            var mainLayer = GetFxController(avatarRoot).layers.Single(layer => layer.name == MainLayerName);
            var states = CollectStates(mainLayer.stateMachine).ToList();
            Assert.That(states.SelectMany(state => state.behaviours), Has.All.InstanceOf<VRCAnimatorTrackingControl>());
            Assert.That(states.Single(state => state.name == "Inactive").behaviours, Is.Empty);
            Assert.That(warnings, Is.EqualTo(new[]
            {
                "[FacialExpressionController] Controlling the weights of face tracking blendshapes sets requires VRChat SDK 3.10.6 or later. The weights are not set.",
            }));
        }
#endif

        private GameObject CreateAvatarWithFaceTrackingWeights()
        {
            var avatarRoot = CreateAvatar(out var fec);
            AddBodyRenderer(avatarRoot);
            fec.controlFaceTrackingWeights = true;
            fec.faceTrackingBlendshapesSets = new List<FaceTrackingBlendshapesSetSetting>
            {
                new FaceTrackingBlendshapesSetSetting { blendshapesSetName = "Mouth", neutralWeight = 1f, expressionWeight = 0f },
            };
            fec.facialExpressionGroups[0].facialExpressions[0].motion = CreateTemporaryClip("Expression A", ("X", 100f));
            return avatarRoot;
        }

        private static List<string> CaptureFacialExpressionControllerWarnings(System.Action action)
        {
            var messages = new List<string>();

            void OnLogMessageReceived(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && condition.StartsWith("[FacialExpressionController]", System.StringComparison.Ordinal))
                {
                    messages.Add(condition);
                }
            }

            Application.logMessageReceived += OnLogMessageReceived;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= OnLogMessageReceived;
            }

            return messages;
        }

        private void ProcessAvatar(GameObject avatarRoot)
        {
            _avatarProcessed = true;
            var errors = ErrorReport.CaptureErrors(() => AvatarProcessor.ProcessAvatar(avatarRoot));

            Assert.That(
                errors.Where(error => error.TheError.Severity >= ErrorSeverity.Error)
                    .Select(error => error.TheError.ToMessage()),
                Is.Empty);
        }

        private static AnimatorController GetFxController(GameObject avatarRoot)
        {
            var descriptor = avatarRoot.GetComponent<VRCAvatarDescriptor>();
            var fx = descriptor.baseAnimationLayers
                .Single(layer => layer.type == VRCAvatarDescriptor.AnimLayerType.FX)
                .animatorController as AnimatorController;
            Assert.That(fx, Is.Not.Null, "FX animator controller was not generated.");
            return fx;
        }

        private void AddBodyRenderer(GameObject avatarRoot)
        {
            var body = AddRenderer(avatarRoot, "Body", "FecBuildTestMesh", "X", "Y");
            body.SetBlendShapeWeight(0, 30f);
            body.SetBlendShapeWeight(1, 0f);
        }

        private SkinnedMeshRenderer AddFaceRenderer(GameObject parent)
        {
            var face = AddRenderer(parent, "Face", "FecBuildTestFaceMesh", "Smile");
            face.SetBlendShapeWeight(0, 40f);
            return face;
        }

        private SkinnedMeshRenderer AddRenderer(GameObject parent, string objectName, string meshName, params string[] blendShapeNames)
        {
            var rendererObject = new GameObject(objectName);
            rendererObject.transform.SetParent(parent.transform, false);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();

            var mesh = new Mesh
            {
                name = meshName,
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 },
            };
            var deltaVertices = new[] { Vector3.forward, Vector3.forward, Vector3.forward };
            foreach (var blendShapeName in blendShapeNames)
            {
                mesh.AddBlendShapeFrame(blendShapeName, 100f, deltaVertices, new Vector3[3], new Vector3[3]);
            }

            _temporaryObjects.Add(mesh);

            renderer.sharedMesh = mesh;
            return renderer;
        }

        private static AnimationClip GetDefaultActiveClip(GameObject avatarRoot)
        {
            var activeClip = GetFxController(avatarRoot).layers
                .Single(layer => layer.name == DefaultLayerName)
                .stateMachine.states
                .Select(child => child.state)
                .Single(state => state.name == "Default Face Active")
                .motion as AnimationClip;
            Assert.That(activeClip, Is.Not.Null);
            return activeClip;
        }

        private AnimationClip CreateTemporaryClip(string name, params (string shape, float value)[] curves)
        {
            var clip = new AnimationClip { name = name };
            foreach (var (shape, value) in curves)
            {
                clip.SetCurve("Body", typeof(SkinnedMeshRenderer), "blendShape." + shape, AnimationCurve.Constant(0f, 1f, value));
            }

            _temporaryObjects.Add(clip);
            return clip;
        }

        private static IEnumerable<AnimatorState> CollectStates(AnimatorStateMachine stateMachine)
        {
            return stateMachine.states
                .Select(child => child.state)
                .Concat(stateMachine.stateMachines.SelectMany(child => CollectStates(child.stateMachine)));
        }

        private static Dictionary<string, float> GetBlendShapeValues(AnimationClip clip)
        {
            return AnimationUtility.GetCurveBindings(clip)
                .Where(binding => binding.type == typeof(SkinnedMeshRenderer) && binding.propertyName.StartsWith("blendShape."))
                .ToDictionary(
                    binding => $"{binding.path}:{binding.propertyName.Substring("blendShape.".Length)}",
                    binding => AnimationUtility.GetEditorCurve(clip, binding).Evaluate(0f));
        }

        private string CreateTemporaryAssetFolder()
        {
            var folderGuid = AssetDatabase.CreateFolder("Assets", "FacialExpressionControllerBuildTests_Temp");
            var folderPath = AssetDatabase.GUIDToAssetPath(folderGuid);
            Assert.That(folderPath, Is.Not.Empty, "Temporary asset folder could not be created.");
            _assetPaths.Add(folderPath);
            return folderPath;
        }

        private GameObject CreateAvatar(out FacialExpressionController fec)
        {
            var avatarRoot = new GameObject("FecBuildTestAvatar");
            _temporaryObjects.Add(avatarRoot);
            avatarRoot.AddComponent<Animator>();

            var descriptor = avatarRoot.AddComponent<VRCAvatarDescriptor>();
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = new[]
            {
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.Base),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.Additive),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.Gesture),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.Action),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.FX),
            };
            descriptor.specialAnimationLayers = new[]
            {
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.Sitting),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.TPose),
                CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType.IKPose),
            };
            descriptor.customExpressions = true;
            descriptor.expressionParameters = CreateTemporary<VRCExpressionParameters>();
            descriptor.expressionParameters.parameters = new VRCExpressionParameters.Parameter[0];
            descriptor.expressionsMenu = CreateTemporary<VRCExpressionsMenu>();

            var fecObject = new GameObject("FacialExpressionController");
            fecObject.transform.SetParent(avatarRoot.transform, false);
            fec = fecObject.AddComponent<FacialExpressionController>();
            fec.generateDefaultFacialExpressionAnimation = false;
            fec.facialExpressionGesturePresets = new List<FacialExpressionGesturePreset>
            {
                CreateTemporary<FacialExpressionGesturePreset>(),
                CreateTemporary<FacialExpressionGesturePreset>(),
            };

            var group = CreateTemporary<FacialExpressionGroup>();
            group.facialExpressions = new List<FacialExpression>
            {
                new FacialExpression { facialExpressionName = "Expression 1" },
                new FacialExpression { facialExpressionName = "Expression 2" },
            };
            fec.facialExpressionGroups = new List<FacialExpressionGroup> { group };

            var menuObject = new GameObject("FacialExpressionMenu");
            menuObject.transform.SetParent(avatarRoot.transform, false);
            menuObject.AddComponent<ModularAvatarMenuInstaller>();
            menuObject.AddComponent<FacialExpressionMenuRoot>();

            return avatarRoot;
        }

        private static VRCAvatarDescriptor.CustomAnimLayer CreateDefaultAnimLayer(VRCAvatarDescriptor.AnimLayerType type)
        {
            return new VRCAvatarDescriptor.CustomAnimLayer
            {
                type = type,
                isDefault = true,
            };
        }

        private T CreateTemporary<T>() where T : ScriptableObject
        {
            var instance = ScriptableObject.CreateInstance<T>();
            _temporaryObjects.Add(instance);
            return instance;
        }

        private static List<float> CollectToggleValues(VRCExpressionsMenu menu, string parameterName)
        {
            var values = new List<float>();
            CollectToggleValues(menu, parameterName, values, new HashSet<VRCExpressionsMenu>());
            return values;
        }

        private static void CollectToggleValues(
            VRCExpressionsMenu menu,
            string parameterName,
            List<float> values,
            HashSet<VRCExpressionsMenu> visited)
        {
            if (menu == null || menu.controls == null || !visited.Add(menu))
            {
                return;
            }

            foreach (var control in menu.controls)
            {
                if (control.type == VRCExpressionsMenu.Control.ControlType.Toggle
                    && control.parameter != null
                    && control.parameter.name == parameterName)
                {
                    values.Add(control.value);
                }

                if (control.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                {
                    CollectToggleValues(control.subMenu, parameterName, values, visited);
                }
            }
        }
    }
}
