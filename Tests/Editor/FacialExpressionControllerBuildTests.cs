using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace MitarashiDango.FacialExpressionController.Editor.Tests
{
    public sealed class FacialExpressionControllerBuildTests
    {
        private readonly List<Object> _temporaryObjects = new List<Object>();
        private bool _avatarProcessed;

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
