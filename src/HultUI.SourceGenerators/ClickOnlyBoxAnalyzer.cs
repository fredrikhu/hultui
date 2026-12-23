using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace HultUI.SourceGenerators;

/// <summary>
/// Flags <c>OnClick</c> on a plain box: a button for the mouse alone.
///
/// <para>A box with a click handler looks and answers like a button, and a screen reader is told it is
/// one, but Tab does not stop at it and Enter and Space do not press it. <c>Pressable</c> does all of
/// it. The framework cannot do it by itself for every box with a handler: each row of a list would be
/// a Tab stop.</para>
///
/// <para><b>Calibration.</b> It says nothing where the keys are someone else's: of an element the same
/// member makes focusable or pressable; of one it calls a list item, tree item, menu item or tab, whose keys
/// are its list's; and of a virtual list's rows, with what is in them (code in the argument of
/// <c>RenderWith</c>, and in the methods whose result is the row). Nor of a handler that only stops the click
/// or marks it handled. What is left in the apps are buttons. A box that listens to clicks and is no button,
/// as a dialog's backdrop, says so with <c>On&lt;ClickEvent&gt;</c>, which the rule leaves alone.</para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ClickOnlyBoxAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "HULTUI004";

    private static readonly DiagnosticDescriptor Rule = new(
        id: DiagnosticId,
        title: "Box with a click handler that the keyboard cannot press",
        messageFormat: "OnClick on a box is for the mouse alone: Tab does not stop at it, and Enter and Space do not press it. "
            + "Use Pressable, or On<ClickEvent> if it is no button.",
        category: "HultUI.Usage",
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Pressable makes a box a button for the mouse, the keyboard and a screen reader. "
            + "A box that only listens to clicks, as a dialog's backdrop, says so with On<ClickEvent>.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var box = start.Compilation.GetTypeByMetadataName("HultUI.Core.Elements.BoxElement");
            var extensions = start.Compilation.GetTypeByMetadataName("HultUI.Core.Builders.ElementExtensions");
            if (box is null || extensions is null) return;   // not a HultUI compilation

            // A type's partial declarations are read once, and only when it has a candidate.
            var rowNames = new ConcurrentDictionary<INamedTypeSymbol, HashSet<string>>(SymbolEqualityComparer.Default);
            start.RegisterOperationAction(ctx => Analyze(ctx, box, extensions, rowNames), OperationKind.Invocation);
        });
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol box, INamedTypeSymbol extensions,
        ConcurrentDictionary<INamedTypeSymbol, HashSet<string>> rowNames)
    {
        var call = (IInvocationOperation)context.Operation;
        // On exactly a box: a Button, a scroll view or an app's own control has its own keys, or not.
        if (call.TargetMethod is not { Name: "OnClick", TypeArguments.Length: 1 } method
            || !SymbolEqualityComparer.Default.Equals(method.ContainingType, extensions)
            || !SymbolEqualityComparer.Default.Equals(method.TypeArguments[0], box)
            || call.Syntax is not InvocationExpressionSyntax { ArgumentList.Arguments: { Count: > 0 } arguments } syntax)
            return;

        if (OnlyEndsTheClick(arguments.Last().Expression) || HasKeys(syntax, call.SemanticModel!) || IsRow(syntax, context.ContainingSymbol, rowNames)) return;

        var name = syntax.Expression is MemberAccessExpressionSyntax access ? access.Name.GetLocation() : syntax.GetLocation();
        context.ReportDiagnostic(Diagnostic.Create(Rule, name));
    }

    /// <summary>A handler that does nothing, or only sets the event's <c>StopPropagation</c> or
    /// <c>Handled</c>: it keeps a click from what is under it.</summary>
    private static bool OnlyEndsTheClick(ExpressionSyntax handler)
    {
        if (handler is not AnonymousFunctionExpressionSyntax lambda) return false;
        if (lambda.ExpressionBody is { } expression) return EndsIt(expression);
        return lambda.Block!.Statements.All(s => s is ExpressionStatementSyntax { Expression: var e } && EndsIt(e));

        static bool EndsIt(ExpressionSyntax e) => e is AssignmentExpressionSyntax
        {
            Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "StopPropagation" or "Handled" },
        };
    }

    /// <summary>
    /// Whether the member that has the call gives the element the keyboard, or says that it is one of a set
    /// that has it: in the same chain of calls, or by the name of the variable that the chain starts from or
    /// is put in. By name, as <see cref="StyleMutationAnalyzer"/>: an element is built and set up in one member.
    /// </summary>
    private static bool HasKeys(InvocationExpressionSyntax call, SemanticModel model)
    {
        var names = new HashSet<string>();

        ExpressionSyntax start = call;
        while (start is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax inner })
        {
            if (GivesKeys(inner)) return true;
            start = inner.Expression;
        }
        // Not the Box of Box.New().
        if (start is IdentifierNameSyntax from && model.GetSymbolInfo(from).Symbol is not ITypeSymbol) names.Add(from.Identifier.ValueText);

        SyntaxNode end = call;
        while (end.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax outer } after)
        {
            if (GivesKeys(after)) return true;
            end = outer;
        }
        if (end.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable }) names.Add(variable.Identifier.ValueText);
        else if (end.Parent is AssignmentExpressionSyntax { Left: IdentifierNameSyntax to }) names.Add(to.Identifier.ValueText);
        if (names.Count == 0) return false;

        return call.FirstAncestorOrSelf<MemberDeclarationSyntax>() is { } member
            && member.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Any(a =>
                GivesKeys(a) && StartOf(a.Expression) is IdentifierNameSyntax element && names.Contains(element.Identifier.ValueText));

        static ExpressionSyntax StartOf(ExpressionSyntax chain)
        {
            while (chain is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax inner }) chain = inner.Expression;
            return chain;
        }
    }

    /// <summary><c>.Pressable(…)</c>, <c>.IsFocusable = …</c>, or a role that is one of a set's.</summary>
    private static bool GivesKeys(MemberAccessExpressionSyntax access) => access.Name.Identifier.ValueText switch
    {
        "Pressable" or "IsFocusable" => true,
        "AccessibleRole" => access.Parent is InvocationExpressionSyntax { ArgumentList.Arguments: { Count: 1 } role } && IsOneOfASet(role[0].Expression),
        "Role" => access.Parent is AssignmentExpressionSyntax set && IsOneOfASet(set.Right),
        _ => false,
    };

    private static bool IsOneOfASet(ExpressionSyntax role) =>
        role is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ListItem" or "TreeItem" or "MenuItem" or "Tab" };

    /// <summary>Whether the code makes a virtual list's row.</summary>
    private static bool IsRow(InvocationExpressionSyntax call, ISymbol containing, ConcurrentDictionary<INamedTypeSymbol, HashSet<string>> rowNames)
    {
        var rows = containing.ContainingType is { } type ? rowNames.GetOrAdd(type, RowMethods) : [];
        return call.Ancestors().Any(a => a switch
        {
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax list } => IsRenderWith(list),
            MethodDeclarationSyntax method => rows.Contains(method.Identifier.ValueText),
            LocalFunctionStatementSyntax function => rows.Contains(function.Identifier.ValueText),
            _ => false,
        });
    }

    private static bool IsRenderWith(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "RenderWith" };

    /// <summary>The names of the methods of a type whose result is a list's row: named in a
    /// <c>RenderWith</c>, as itself or as what its lambda returns, or returned by one that is.</summary>
    private static HashSet<string> RowMethods(INamedTypeSymbol type)
    {
        var nodes = type.DeclaringSyntaxReferences.SelectMany(d => d.GetSyntax().DescendantNodes()).ToList();
        var methods = nodes.OfType<MethodDeclarationSyntax>().Select(m => (m.Identifier, Node: (SyntaxNode)m, m.ExpressionBody))
            .Concat(nodes.OfType<LocalFunctionStatementSyntax>().Select(f => (f.Identifier, Node: (SyntaxNode)f, f.ExpressionBody)))
            .ToLookup(m => m.Identifier.ValueText);
        var rows = new HashSet<string>();
        foreach (var list in nodes.OfType<InvocationExpressionSyntax>().Where(IsRenderWith))
            foreach (var argument in list.ArgumentList.Arguments)
            {
                if (argument.Expression is IdentifierNameSyntax method) Add(method.Identifier.ValueText);
                foreach (var lambda in argument.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>()) AddResults(lambda, lambda.ExpressionBody);
            }
        return rows;

        void Add(string name)
        {
            if (!rows.Add(name)) return;
            foreach (var method in methods[name]) AddResults(method.Node, method.ExpressionBody?.Expression);
        }

        void AddResults(SyntaxNode function, ExpressionSyntax? body)
        {
            if (body is not null) AddResult(body);
            foreach (var result in function.DescendantNodes(n => n == function || n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                .OfType<ReturnStatementSyntax>())
                if (result.Expression is { } value) AddResult(value);
        }

        void AddResult(ExpressionSyntax value)
        {
            switch (value)
            {
                case InvocationExpressionSyntax { Expression: IdentifierNameSyntax method }: Add(method.Identifier.ValueText); break;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax chain }: AddResult(chain.Expression); break;
                case ConditionalExpressionSyntax choice: AddResult(choice.WhenTrue); AddResult(choice.WhenFalse); break;
                case SwitchExpressionSyntax choice: foreach (var arm in choice.Arms) AddResult(arm.Expression); break;
                case ParenthesizedExpressionSyntax inner: AddResult(inner.Expression); break;
            }
        }
    }
}
