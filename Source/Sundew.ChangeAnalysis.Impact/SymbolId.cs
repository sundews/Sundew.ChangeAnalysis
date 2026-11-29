// --------------------------------------------------------------------------------------------------------------------
// <copyright file="SymbolId.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact;

using Microsoft.CodeAnalysis;

/// <summary>
/// Identifies a symbol across the projects of a code base by the assembly that declares it and its documentation comment id.
/// The same symbol has the same id in every project that sees it, also when a project is compiled for several target frameworks.
/// </summary>
/// <param name="Assembly">The name of the assembly that declares the symbol.</param>
/// <param name="Id">The documentation comment id of the symbol, such as <c>M:Shop.OrderService.Place(Shop.Order)</c>. For an assembly it is <c>A:</c> followed by the name of the assembly.</param>
public readonly record struct SymbolId(string Assembly, string Id)
{
    private const string AssemblyPrefix = "A:";

    /// <summary>
    /// Creates the id of the assembly with the specified name.
    /// </summary>
    /// <param name="assemblyName">The name of the assembly.</param>
    /// <returns>The id of the assembly.</returns>
    public static SymbolId ForAssembly(string assemblyName)
    {
        return new SymbolId(assemblyName, AssemblyPrefix + assemblyName);
    }

    /// <summary>
    /// Tries to create the id of the specified symbol.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <param name="symbolId">The id of the definition of the symbol.</param>
    /// <returns><c>true</c>, if the symbol can be identified, otherwise <c>false</c>, which is the case for symbols that are local to a member, such as parameters and local functions.</returns>
    public static bool TryCreate(ISymbol symbol, out SymbolId symbolId)
    {
        if (symbol is IAssemblySymbol assemblySymbol)
        {
            symbolId = ForAssembly(assemblySymbol.Name);
            return true;
        }

        var definition = symbol.OriginalDefinition;
        var assembly = definition.ContainingAssembly;
        var documentationCommentId = definition.GetDocumentationCommentId();
        if (assembly == null || documentationCommentId == null || documentationCommentId.Length == 0)
        {
            symbolId = default;
            return false;
        }

        symbolId = new SymbolId(assembly.Name, documentationCommentId);
        return true;
    }

    /// <summary>
    /// Returns a <see cref="string" /> that represents this instance.
    /// </summary>
    /// <returns>
    /// A <see cref="string" /> that represents this instance.
    /// </returns>
    public override string ToString()
    {
        return $"{this.Id} in {this.Assembly}";
    }
}
