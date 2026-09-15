using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace CatModManager.Capabilities;

internal static class DragOffset
{
    /// <summary>
    /// Builds a vertical offset for <see cref="TransformOperations.Parse"/>.
    ///
    /// Fixed-point on purpose. The default double formatting switches to scientific notation for
    /// very small magnitudes, and the offsets here are differences between two nearly equal
    /// coordinates — a fast drag produces values like 1E-14 routinely. The parser has no notion of
    /// an exponent and throws "Invalid unit: E-14px", which took the whole window down.
    /// Sub-pixel precision is worthless for a translation anyway.
    /// </summary>
    public static ITransform Translate(double y)
    {
        if (double.IsNaN(y) || double.IsInfinity(y)) y = 0;
        return TransformOperations.Parse(
            "translateY(" + y.ToString("0.###", CultureInfo.InvariantCulture) + "px)");
    }
}
