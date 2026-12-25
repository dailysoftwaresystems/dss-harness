using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a C# node writes, by its syntax: the one owner of what is a write, which every reading of what a variable or a member
/// is given reads alike - the extractor's of a variable's values and of a member's writes, the binder's of what a body gives
/// a local and of what a type's constructors give a member. A store (<c>x = v</c>), a coalescing assignment (<c>x ??= v</c>,
/// which keeps what it held or gives <c>v</c>), a compound one (<c>x += v</c>), an increment or a decrement, each target a
/// deconstruction (<c>(x, (y, z)) = t</c>) or a foreach (<c>foreach ((x, y) in ts)</c>) writes at any depth of tuples, and an
/// argument given by <c>ref</c> or <c>out</c>. A declaration (<c>var (x, y) = t</c>, <c>out var x</c>) writes no target that
/// was there before it: its target is no name the code had - what each declares a variable with is the owner's too
/// (<see cref="Declared"/>), and what each write's value is made of (<see cref="Made"/>); and each write a body makes as its
/// compiler binds it, the one loop every bound reader of writes takes (<see cref="In"/>). Where the compiler binds the node,
/// an event's <c>+=</c> and a delegate's - a field's, a property's, a variable's of a delegate type - are a subscription:
/// each stores the handler it is given beside those the target holds, as an event's add accessor is given it; and an
/// event's <c>-=</c> and a delegate's are a removal: the handler is taken out of those the target holds - given an event's
/// remove accessor as its value, or removed by the runtime from a delegate's - which runs nothing of it, and gives the
/// target no value of its own (<see cref="CSharpWrite.Gives"/>). A <c>+=</c> or a <c>-=</c> the compiler does not bind is a
/// compound assignment. A tuple is a value: where the compiler binds a target as an item of a tuple, the write - of whatever
/// kind - is one of what holds the tuple, a variable, a field, a property or an item of a list, given another tuple no place
/// says whole (<see cref="CSharpWriteKind.Item"/>), but a removal, which stays one of what holds the tuple: every reader of a
/// write's target reads it so, never the item.
/// </summary>
internal static class CSharpWrites
{
    /// <summary>Each write <paramref name="node"/> makes, in the order its code writes its targets; none where it writes nothing.</summary>
    /// <param name="node">A node of a file's syntax.</param>
    /// <param name="model">The semantic model of the node's tree, which tells a subscription; null where none binds it.</param>
    public static IReadOnlyList<CSharpWrite> Of(SyntaxNode node, SemanticModel? model)
    {
        ArgumentNullException.ThrowIfNull(node);
        var writes = Written(node, model);
        return model is null || writes.Count == 0 ? writes : [.. writes.Select(write => Held(write, model))];
    }

    /// <summary>
    /// <paramref name="write"/>, of what holds the tuple where its target is an item of one as <paramref name="model"/> binds it -
    /// at any depth of tuples held in tuples (<see cref="CSharpLibraries.TuplePlace"/>): a write of the holder, of a value no place
    /// says (<see cref="CSharpWriteKind.Item"/>) - a removal one of the holder still, of the handler it takes out; else as it is.
    /// </summary>
    private static CSharpWrite Held(CSharpWrite write, SemanticModel model)
    {
        var target = write.Target;

        while (target is MemberAccessExpressionSyntax access && CSharpLibraries.TuplePlace(model.GetSymbolInfo(access).Symbol) is not null)
        {
            Work.Step();
            target = CSharpExtractor.Bare(access.Expression) ?? access.Expression;
        }

        return target == write.Target ? write
            : write.Kind == CSharpWriteKind.Removal ? write with { Target = target }
            : write with { Target = target, Kind = CSharpWriteKind.Item, Value = null, Part = null };
    }

    /// <summary>Each write <paramref name="node"/> makes as its code names its targets (<see cref="Of"/>).</summary>
    private static IReadOnlyList<CSharpWrite> Written(SyntaxNode node, SemanticModel? model)
    {
        switch (node)
        {
            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.AddAssignmentExpression) && Delegated(assignment, model) is true:
                return [new CSharpWrite(assignment.Left, CSharpWriteKind.Subscription, assignment.Right)];

            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SubtractAssignmentExpression) && Delegated(assignment, model) is false:
                return [new CSharpWrite(assignment.Left, CSharpWriteKind.Removal, assignment.Right)];

            case AssignmentExpressionSyntax { Left: TupleExpressionSyntax targets } assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                return Leaves(targets, CSharpWriteKind.Deconstruction, assignment.Right, assignment.Right);

            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression):
                return [new CSharpWrite(assignment.Left, CSharpWriteKind.Store, assignment.Right)];

            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.CoalesceAssignmentExpression):
                return [new CSharpWrite(assignment.Left, CSharpWriteKind.Coalesce, assignment.Right)];

            case AssignmentExpressionSyntax assignment:
                return [new CSharpWrite(assignment.Left, CSharpWriteKind.Compound, null)];

            case PrefixUnaryExpressionSyntax stepped when stepped.IsKind(SyntaxKind.PreIncrementExpression) || stepped.IsKind(SyntaxKind.PreDecrementExpression):
                return [new CSharpWrite(stepped.Operand, CSharpWriteKind.Step, null)];

            case PostfixUnaryExpressionSyntax stepped when stepped.IsKind(SyntaxKind.PostIncrementExpression) || stepped.IsKind(SyntaxKind.PostDecrementExpression):
                return [new CSharpWrite(stepped.Operand, CSharpWriteKind.Step, null)];

            case ForEachVariableStatementSyntax { Variable: TupleExpressionSyntax targets } loop:
                return Leaves(targets, CSharpWriteKind.Iteration, null, loop.Expression);

            case ArgumentSyntax passed when passed.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || passed.RefKindKeyword.IsKind(SyntaxKind.OutKeyword):
                return [new CSharpWrite(passed.Expression, CSharpWriteKind.ByReference, null)];

            // ref x: a reference a variable is given or a function gives back, which any code that has it may write by.
            case RefExpressionSyntax referred when !IsReadOnly(referred):
                return [new CSharpWrite(referred.Expression, CSharpWriteKind.ByReference, null)];

            default:
                return [];
        }
    }

    /// <summary>
    /// Whether nothing is written by the reference <paramref name="referred"/> makes, as the code around it says: the value of a
    /// variable declared <c>ref readonly</c>, or what a function or a property declared so gives back; past a branch of a conditional.
    /// </summary>
    private static bool IsReadOnly(RefExpressionSyntax referred)
    {
        SyntaxNode at = referred;

        while (at.Parent is ConditionalExpressionSyntax or ParenthesizedExpressionSyntax or RefExpressionSyntax)
        {
            at = at.Parent;
        }

        var declared = at.Parent switch
        {
            EqualsValueClauseSyntax { Parent.Parent: VariableDeclarationSyntax variable } => variable.Type,
            ReturnStatementSyntax or ArrowExpressionClauseSyntax => at.Ancestors().Select(around => around switch
            {
                MethodDeclarationSyntax method => method.ReturnType,
                LocalFunctionStatementSyntax function => function.ReturnType,
                BasePropertyDeclarationSyntax property => property.Type,
                ParenthesizedLambdaExpressionSyntax { ReturnType: { } returned } => returned,
                _ => null,
            }).FirstOrDefault(type => type is not null),
            _ => null,
        };

        return declared is RefTypeSyntax type && type.ReadOnlyKeyword.IsKind(SyntaxKind.ReadOnlyKeyword);
    }

    /// <summary>
    /// Each variable <paramref name="node"/> declares with what its value is made of, in the order its code writes them; none
    /// where it declares none, or none with a value: a declarator's initializer; a foreach's variable - and each its
    /// deconstruction declares - the sequence it goes through; each a deconstruction declares (<c>var (x, y) = t</c>) its
    /// element written out, else what it takes apart; each a pattern declares, at any depth of it, what the pattern tests - an
    /// <c>is</c>'s value, a switch's. A variable declared where it is written - an <c>out var</c>, a typed element of a
    /// deconstruction's tuple - is a write's target (<see cref="Of"/>).
    /// </summary>
    /// <param name="node">A node of a file's syntax.</param>
    public static IReadOnlyList<CSharpDeclared> Declared(SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        return node switch
        {
            VariableDeclaratorSyntax { Initializer.Value: { } value } declarator => [new CSharpDeclared(declarator, declarator.Identifier, value)],
            ForEachStatementSyntax loop => [new CSharpDeclared(loop, loop.Identifier, loop.Expression)],
            ForEachVariableStatementSyntax { Variable: DeclarationExpressionSyntax declaration } loop => Designated(declaration, loop.Expression),
            AssignmentExpressionSyntax { Left: DeclarationExpressionSyntax declaration } assignment => Taken(declaration.Designation, assignment.Right),
            IsPatternExpressionSyntax tested => Designated(tested.Pattern, tested.Expression),
            SwitchExpressionSyntax switched => [.. switched.Arms.SelectMany(arm => Designated(arm.Pattern, switched.GoverningExpression))],
            SwitchStatementSyntax switched => [.. switched.Sections.SelectMany(section => section.Labels.OfType<CasePatternSwitchLabelSyntax>()).SelectMany(label => Designated(label.Pattern, switched.Expression))],
            _ => [],
        };
    }

    /// <summary>
    /// The expression the value <paramref name="write"/>, one <paramref name="node"/> makes, is made of, as the code writes it:
    /// a store's or a coalescing assignment's value, a subscription's handler, a compound assignment's operand, a
    /// deconstruction's element written out - else what it takes apart - the sequence a foreach's deconstruction goes through,
    /// and the call an argument by <c>ref</c> or <c>out</c> is given to; none of an increment or a decrement, of a removal -
    /// which gives the target nothing (<see cref="CSharpWrite.Gives"/>) -, of an argument given to no call, nor of a write
    /// through an item of a tuple, which gives what holds it a tuple no place says (<see cref="CSharpWriteKind.Item"/>).
    /// </summary>
    /// <param name="node">The node that makes the write.</param>
    /// <param name="write">One of the writes it makes (<see cref="Of"/>).</param>
    public static ExpressionSyntax? Made(SyntaxNode node, CSharpWrite write)
    {
        ArgumentNullException.ThrowIfNull(node);

        return write.Kind switch
        {
            CSharpWriteKind.Store or CSharpWriteKind.Coalesce or CSharpWriteKind.Subscription => write.Value,
            CSharpWriteKind.Compound => (node as AssignmentExpressionSyntax)?.Right,
            CSharpWriteKind.Deconstruction => write.Value ?? (node as AssignmentExpressionSyntax)?.Right,
            CSharpWriteKind.Iteration => (node as ForEachVariableStatementSyntax)?.Expression,
            CSharpWriteKind.ByReference => node is ArgumentSyntax ? node.Parent?.Parent as ExpressionSyntax : null,
            _ => null,
        };
    }

    /// <summary>
    /// Each write the code of <paramref name="body"/> makes, at any depth of it, as <paramref name="model"/> binds it, that gives
    /// its target a value of its own (<see cref="CSharpWrite.Gives"/>) - a removal gives none: the operation of its target and
    /// the value it gives (<see cref="Given"/>), in the order the code makes them - the one loop over a body's bound writes,
    /// each reader keeping the targets it reads (a local, a member, a framework's property).
    /// </summary>
    /// <param name="model">The semantic model of the body's tree.</param>
    /// <param name="body">The code: a body, a declaration, any node.</param>
    public static IEnumerable<(IOperation? Target, CSharpGiven Value)> In(SemanticModel model, SyntaxNode body)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(body);

        return Writes();

        IEnumerable<(IOperation? Target, CSharpGiven Value)> Writes()
        {
            foreach (var node in body.DescendantNodesAndSelf())
            {
                Work.Step();

                foreach (var write in Of(node, model))
                {
                    if (write.Gives)
                    {
                        yield return (model.GetOperation(write.Target), Given(model, node, write));
                    }
                }
            }
        }
    }

    /// <summary>
    /// The value <paramref name="write"/>, one <paramref name="node"/> makes, gives as <paramref name="model"/> binds it: a store's
    /// or a coalescing assignment's, the assignment's own value as its compiler binds it; a subscription's or a removal's
    /// handler, a deconstruction's element written out; else, of a target a deconstruction or a foreach writes, what it takes
    /// apart and the steps to the target's part of it (<see cref="CSharpWrite.Part"/>) - each item of a foreach's sequence
    /// first; none where no place says it - of a write through an item of a tuple (<see cref="CSharpWriteKind.Item"/>), whatever
    /// the code writes there.
    /// </summary>
    /// <param name="model">The semantic model of the node's tree.</param>
    /// <param name="node">The node that makes the write.</param>
    /// <param name="write">One of the writes it makes (<see cref="Of"/>).</param>
    public static CSharpGiven Given(SemanticModel model, SyntaxNode node, CSharpWrite write)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(node);

        return write.Kind == CSharpWriteKind.Item ? CSharpGiven.Of(null)
            : write.Kind is CSharpWriteKind.Store or CSharpWriteKind.Coalesce ? CSharpGiven.Of((model.GetOperation(node) as IAssignmentOperation)?.Value)
            : write.Value is { } value ? CSharpGiven.Of(model.GetOperation(value))
            : write.Part is { } part ? new CSharpGiven(model.GetOperation(part.Of), [.. (write.Kind == CSharpWriteKind.Iteration ? [CSharpStep.Item] : Array.Empty<CSharpStep>()), .. part.Places.Select(place => new CSharpStep(place))])
            : CSharpGiven.Of(null);
    }

    /// <summary>
    /// Each variable <paramref name="designation"/>, a deconstruction's, declares at any depth of it, made of its element of
    /// <paramref name="value"/> where each tuple above it is written out there with as many elements, else of what that tuple
    /// is; read by a stack of its own.
    /// </summary>
    private static List<CSharpDeclared> Taken(VariableDesignationSyntax designation, ExpressionSyntax value)
    {
        var declared = new List<CSharpDeclared>();
        var open = new Stack<(VariableDesignationSyntax Designation, ExpressionSyntax Value)>();
        open.Push((designation, value));

        while (open.TryPop(out var at))
        {
            Work.Step();

            if (at.Designation is SingleVariableDesignationSyntax single)
            {
                declared.Add(new CSharpDeclared(single, single.Identifier, at.Value));
            }
            else if (at.Designation is ParenthesizedVariableDesignationSyntax parts)
            {
                var written = at.Value is TupleExpressionSyntax tuple && tuple.Arguments.Count == parts.Variables.Count ? tuple : null;

                for (var place = parts.Variables.Count - 1; place >= 0; place--)
                {
                    open.Push((parts.Variables[place], written?.Arguments[place].Expression ?? at.Value));
                }
            }
        }

        return declared;
    }

    /// <summary>Each variable <paramref name="declaring"/> - a pattern, a declaration expression - declares at any depth of it, made of <paramref name="made"/>.</summary>
    private static List<CSharpDeclared> Designated(SyntaxNode declaring, ExpressionSyntax made)
        => [.. Work.Each(declaring.DescendantNodesAndSelf()).OfType<SingleVariableDesignationSyntax>().Select(designation => new CSharpDeclared(designation, designation.Identifier, made))];

    /// <summary>
    /// Whether a <c>+=</c> or a <c>-=</c> adds a handler, as <paramref name="model"/> binds it, or removes it: an event's, by its
    /// accessor, or a delegate's, by the combination and the removal the runtime makes. Null where it is neither an event's nor
    /// a delegate's, or nothing binds it.
    /// </summary>
    private static bool? Delegated(AssignmentExpressionSyntax assignment, SemanticModel? model) => model?.GetOperation(assignment) switch
    {
        IEventAssignmentOperation { Adds: var adds } => adds,
        ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, Target.Type.TypeKind: TypeKind.Delegate } => true,
        ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Subtract, Target.Type.TypeKind: TypeKind.Delegate } => false,
        _ => null,
    };

    /// <summary>
    /// Each target <paramref name="targets"/> holds at any depth of tuples, read by a stack of its own: with the element of
    /// <paramref name="value"/> at its place where each tuple above it is written out there with as many elements, and with
    /// what it takes apart and the places down to it (<see cref="CSharpWrite.Part"/>): the nearest element written out above
    /// it, else <paramref name="taken"/> - at the top, <paramref name="taken"/> whatever is written out.
    /// </summary>
    private static List<CSharpWrite> Leaves(TupleExpressionSyntax targets, CSharpWriteKind kind, ExpressionSyntax? value, ExpressionSyntax taken)
    {
        var leaves = new List<CSharpWrite>();
        var open = new Stack<(TupleExpressionSyntax Targets, ExpressionSyntax? Value, ExpressionSyntax Of, ImmutableArray<int> Places, bool Top)>();
        open.Push((targets, value, taken, [], true));

        while (open.TryPop(out var at))
        {
            var written = at.Value is TupleExpressionSyntax tuple && tuple.Arguments.Count == at.Targets.Arguments.Count ? tuple : null;

            for (var place = 0; place < at.Targets.Arguments.Count; place++)
            {
                Work.Step();

                var element = written?.Arguments[place].Expression;

                if (at.Targets.Arguments[place].Expression is TupleExpressionSyntax inner)
                {
                    open.Push(element is null ? (inner, null, at.Of, at.Places.Add(place), false) : (inner, element, element, [], false));
                }
                else
                {
                    leaves.Add(new CSharpWrite(at.Targets.Arguments[place].Expression, kind, element) { Part = at.Top || element is null ? (at.Of, at.Places.Add(place)) : null });
                }
            }
        }

        return leaves;
    }
}

/// <summary>How a node writes a target (<see cref="CSharpWrites"/>).</summary>
internal enum CSharpWriteKind
{
    /// <summary>A store: <c>x = v</c>.</summary>
    Store,

    /// <summary>A coalescing assignment: <c>x ??= v</c>, which keeps what the target held or gives it <c>v</c>.</summary>
    Coalesce,

    /// <summary>A compound assignment: <c>x += v</c> and the rest, of a value no place says.</summary>
    Compound,

    /// <summary>An increment or a decrement, of a value no place says.</summary>
    Step,

    /// <summary>A target a deconstruction writes: <c>(x, y) = t</c>.</summary>
    Deconstruction,

    /// <summary>A target a foreach's deconstruction writes, each time round: <c>foreach ((x, y) in ts)</c>, a part of an item of the sequence it goes through.</summary>
    Iteration,

    /// <summary>
    /// An argument given by <c>ref</c> or <c>out</c>, which the callee may write, and what a <c>ref</c> expression is of - a <c>ref</c>
    /// variable's value, what a function gives back by <c>ref</c> -, which any code that has the reference may: of a value no place says.
    /// </summary>
    ByReference,

    /// <summary>An event's <c>+=</c> or a delegate's, as its compiler binds it: the handler stored in the target, beside those it holds.</summary>
    Subscription,

    /// <summary>
    /// An event's <c>-=</c> or a delegate's, as its compiler binds it: the handler taken out of those the target holds - given
    /// the event's remove accessor as its value, or removed by the runtime from a
    /// delegate's, which runs nothing of it. The target holds what it held, less the handler.
    /// </summary>
    Removal,

    /// <summary>
    /// A write of whatever kind through an item of the tuple its target holds, which the target is then (<see cref="CSharpWrites.Of"/>):
    /// a tuple is a value, so the target is given another, which no place says whole - its <see cref="CSharpWrite.Value"/> and
    /// its <see cref="CSharpWrite.Part"/> none. A removal through one stays a removal, of what holds the tuple.
    /// </summary>
    Item,
}

/// <summary>A variable a node declares with a value (<see cref="CSharpWrites.Declared"/>).</summary>
/// <param name="Declarer">The syntax its compiler declares the variable's symbol by: a declarator, a foreach, a designation.</param>
/// <param name="Name">The variable's name, as the code writes it.</param>
/// <param name="Made">The expression its value is made of.</param>
internal readonly record struct CSharpDeclared(SyntaxNode Declarer, SyntaxToken Name, ExpressionSyntax Made);

/// <summary>A write a node makes (<see cref="CSharpWrites.Of"/>).</summary>
/// <param name="Target">What it writes, as the code names it.</param>
/// <param name="Kind">How it writes it.</param>
/// <param name="Value">
/// The value the code says it gives: a store's, a coalescing assignment's, a subscription's or a removal's handler, a
/// deconstruction's element at the target's place of a tuple written out; null where no place says it.
/// </param>
internal readonly record struct CSharpWrite(ExpressionSyntax Target, CSharpWriteKind Kind, ExpressionSyntax? Value)
{
    /// <summary>
    /// Of a target a deconstruction or a foreach writes at the top of its tuple, or deeper where no element written out gives
    /// it: what it takes apart - the value, the nearest element written out above it, or the sequence a foreach takes each
    /// item of apart (<see cref="CSharpWriteKind.Iteration"/>) - and the target's place in it at each depth down to it; null
    /// for any other.
    /// </summary>
    public (ExpressionSyntax Of, ImmutableArray<int> Places)? Part { get; init; }

    /// <summary>
    /// Whether it gives its target a value of its own, which every reading of what a variable or a member may hold reads: every
    /// write but a removal, which leaves the target what it held, less the handler.
    /// </summary>
    public bool Gives => Kind != CSharpWriteKind.Removal;
}

/// <summary>
/// A step from a value to what it holds, as a deconstruction or a foreach takes it apart (<see cref="CSharpGiven"/>): each
/// item of a sequence (<see cref="Item"/>), or the part at a place of a tuple.
/// </summary>
/// <param name="Place">The part's place among the tuple's; less than zero for each item of a sequence.</param>
internal readonly record struct CSharpStep(int Place)
{
    /// <summary>Each item of a sequence.</summary>
    public static CSharpStep Item { get; } = new(-1);
}

/// <summary>
/// A value a write gives, as its compiler binds it (<see cref="CSharpWrites.Given"/>): the operation it is made of, null
/// where no place says it, and the steps from that value to what the target is given - none, but of a part a deconstruction
/// or a foreach takes apart.
/// </summary>
/// <param name="Value">The operation the value is made of.</param>
/// <param name="Steps">The steps from it to the value given, in the order they are taken.</param>
internal readonly record struct CSharpGiven(IOperation? Value, ImmutableArray<CSharpStep> Steps)
{
    /// <summary>The value <paramref name="value"/> itself.</summary>
    public static CSharpGiven Of(IOperation? value) => new(value, []);

    /// <summary>The value itself, where no step is taken from it; null where one is.</summary>
    public IOperation? Plain => Steps.IsEmpty ? Value : null;
}
