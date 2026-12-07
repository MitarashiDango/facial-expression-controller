using UnityEngine;

namespace MitarashiDango.FacialExpressionController
{
    public enum ZeroCurveRemovalMode
    {
        [InspectorName("全体の設定に従う")]
        UseControllerSetting = 0,

        [InspectorName("除去する")]
        Remove = 1,

        [InspectorName("除去しない")]
        Keep = 2,
    }
}
