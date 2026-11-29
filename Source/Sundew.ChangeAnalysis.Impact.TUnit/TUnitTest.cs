// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TUnitTest.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.TUnit;

using Sundew.ChangeAnalysis.Impact.EntryPoints;

/// <summary>
/// A TUnit test: a test method as it is run for a test class. A test that a class inherits is a test of that class.
/// A test method that is run for several sets of arguments is one test.
/// </summary>
/// <param name="Symbol">The id of the test method.</param>
/// <param name="Name">The full name of the test: the namespace, the test class and the test method.</param>
/// <param name="AssemblyName">The name of the assembly of the test class.</param>
/// <param name="Namespace">The namespace of the test class, which is empty for the global namespace.</param>
/// <param name="ClassName">The name of the test class.</param>
/// <param name="MethodName">The name of the test method.</param>
public sealed record TUnitTest(SymbolId Symbol, string Name, string AssemblyName, string Namespace, string ClassName, string MethodName) : EntryPoint(Symbol, Name)
{
    /// <summary>
    /// Gets the filter that selects the test when it is passed to the test application of its assembly as <c>--treenode-filter</c>.
    /// </summary>
    public string TreeNodeFilter => TUnitTreeNodeFilter.GetFilter(this.AssemblyName, this.Namespace, this.ClassName, this.MethodName);
}
