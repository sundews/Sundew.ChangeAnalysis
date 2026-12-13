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
/// A dynamic test that a builder adds is a test of the method its expression calls, and a builder whose tests are not found is a test that stands for every test of the test project.
/// </summary>
/// <param name="Symbol">The id of the test method.</param>
/// <param name="Name">The full name of the test: the namespace, the test class and the test method.</param>
/// <param name="AssemblyName">The name of the assembly of the test class, the first part of the tree node path of the test, or <c>*</c> for any.</param>
/// <param name="Namespace">The namespace of the test class, which is empty for the global namespace.</param>
/// <param name="ClassName">The name of the test class, or <c>*</c> for any.</param>
/// <param name="MethodName">The name of the test method, or <c>*</c> for any.</param>
public sealed record TUnitTest(SymbolId Symbol, string Name, string AssemblyName, string Namespace, string ClassName, string MethodName) : EntryPoint(Symbol, Name)
{
    /// <summary>
    /// Gets the name of the assembly of the test project that runs the test, when it is not <see cref="AssemblyName"/>:
    /// for a dynamic test of a test class of a referenced project, and for a builder whose tests are not found.
    /// </summary>
    public string? ApplicationAssemblyName { get; init; }

    /// <summary>
    /// Gets the name of the assembly of the test project that runs the test. It is that of the test class, also when the test method is declared in a base class of another assembly,
    /// unless <see cref="ApplicationAssemblyName"/> says otherwise.
    /// </summary>
    public override string Assembly => this.ApplicationAssemblyName ?? this.AssemblyName;

    /// <summary>
    /// Gets the filter that selects the test when it is passed to the test application of its assembly as <c>--treenode-filter</c>.
    /// </summary>
    public string TreeNodeFilter => TUnitTreeNodeFilter.GetFilter(this.AssemblyName, this.Namespace, this.ClassName, this.MethodName);
}
