using System.Collections.Generic;
using Avalonia.Data.Converters;

namespace CatModManager.Ui.Views;

/// <summary>Every group a mod is in, as one line.</summary>
public static class GroupsText
{
    public static readonly IValueConverter Converter =
        new FuncValueConverter<IReadOnlyList<string>?, string>(groups => string.Join(", ", groups ?? []));
}
