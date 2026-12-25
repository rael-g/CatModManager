using System;

namespace CatModManager.Core.Recipes;

/// <summary>A recipe that cannot be read or written. The message is for the user.</summary>
public sealed class RecipeException(string message, Exception? inner = null) : Exception(message, inner);
