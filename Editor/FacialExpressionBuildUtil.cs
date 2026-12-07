using System.Collections.Generic;
using System.Linq;
using MitarashiDango.FacialExpressionController;

namespace MitarashiDango.FacialExpressionController.Editor
{
    internal static class FacialExpressionBuildUtil
    {
        public static IEnumerable<FacialExpressionGroup> GetValidGroups(FacialExpressionController fec)
        {
            return fec.facialExpressionGroups?
                .Where(g => g != null && g.facialExpressions != null)
                ?? Enumerable.Empty<FacialExpressionGroup>();
        }

        public static IEnumerable<FacialExpression> GetFacialExpressions(FacialExpressionController fec)
        {
            var facialExpressions = new List<FacialExpression>();

            if (fec.facialExpressionGesturePresets != null)
            {
                foreach (var preset in fec.facialExpressionGesturePresets)
                {
                    if (preset == null)
                    {
                        continue;
                    }

                    facialExpressions.Add(preset.fist);
                    facialExpressions.Add(preset.handOpen);
                    facialExpressions.Add(preset.fingerPoint);
                    facialExpressions.Add(preset.victory);
                    facialExpressions.Add(preset.rockNRoll);
                    facialExpressions.Add(preset.handGun);
                    facialExpressions.Add(preset.thumbsUp);
                }
            }

            foreach (var group in GetValidGroups(fec))
            {
                facialExpressions.AddRange(group.facialExpressions);
            }

            return facialExpressions;
        }
    }
}
