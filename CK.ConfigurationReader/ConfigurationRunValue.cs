using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace CK.Core;

/// <summary>
/// A value of a configuration model that its code can change while the application runs: a property of the
/// <see cref="ConfigurationLevel.Run"/> level (<see cref="RunAttribute"/>) of the model, or of one of its nested models.
/// The App builder declares the run values of a section (a <c>"$LOCK"</c> can restrict them) and the engine of the
/// dynamic configuration generates their accessors, both from <see cref="TryCollect"/>: the rule is written once.
/// <list type="bullet">
///   <item>A run value is a basic value: a number, a boolean, a string, an enum, a <see cref="TimeSpan"/> or a
///   <see cref="Guid"/> (see <see cref="IsRunValueType(Type)"/>). <see cref="RunAttribute"/> on a nested model, a list, a
///   dictionary, a secret or a nullable value type is an error.</item>
///   <item>Its property has a public <c>set</c> (not an <c>init</c>): its value changes after the construction.</item>
///   <item>Its path is fixed: a nested model is entered for its own run values, a model in a list or in a dictionary
///   can't have one.</item>
/// </list>
/// </summary>
public sealed class ConfigurationRunValue
{
    ConfigurationRunValue( IReadOnlyList<string> names, Type valueType )
    {
        Names = names;
        ValueType = valueType;
        Path = string.Join( ':', names );
    }

    /// <summary>
    /// Gets the names of the properties from the model to the value (the last one): the keys of the configuration and
    /// the C# properties.
    /// </summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>
    /// Gets the path of the value relative to the section of the model: the <see cref="Names"/>, ':' separated
    /// (<c>"Options:Delay"</c>).
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets the type of the value: the type of its property.
    /// </summary>
    public Type ValueType { get; }

    /// <summary>
    /// Gets whether a type is the type of a run value: a number (<see cref="int"/>, <see cref="long"/>,
    /// <see cref="double"/>, <see cref="decimal"/>), a <see cref="bool"/>, a <see cref="string"/>, an enum, a
    /// <see cref="TimeSpan"/> or a <see cref="Guid"/>.
    /// </summary>
    /// <param name="t">The type.</param>
    /// <returns>True for the type of a run value.</returns>
    public static bool IsRunValueType( Type t )
    {
        Throw.CheckNotNullArgument( t );
        return t.IsEnum
               || t == typeof( string ) || t == typeof( bool ) || t == typeof( int ) || t == typeof( long )
               || t == typeof( double ) || t == typeof( decimal )
               || t == typeof( TimeSpan ) || t == typeof( Guid );
    }

    /// <summary>
    /// Collects the run values of a model and checks their rules (see <see cref="ConfigurationRunValue"/>).
    /// </summary>
    /// <param name="description">The description of the model.</param>
    /// <param name="values">The run values, in the order of the properties (a nested model is entered in place).</param>
    /// <param name="error">The errors (one per line) when a declaration is invalid.</param>
    /// <returns>True on success, false when a declaration is invalid.</returns>
    public static bool TryCollect( ConfigurationModelDescription description,
                                   out IReadOnlyList<ConfigurationRunValue> values,
                                   [NotNullWhen( false )] out string? error )
    {
        Throw.CheckNotNullArgument( description );
        var result = new List<ConfigurationRunValue>();
        var errors = new List<string>();
        Collect( description, [], inCollection: false, [description.ModelType], result, errors );
        values = errors.Count == 0 ? result : [];
        error = errors.Count == 0 ? null : string.Join( Environment.NewLine, errors );
        return error == null;
    }

    static void Collect( ConfigurationModelDescription d,
                         IReadOnlyList<string> names,
                         bool inCollection,
                         HashSet<Type> entered,
                         List<ConfigurationRunValue> result,
                         List<string> errors )
    {
        foreach( var p in d.Properties )
        {
            if( p.Level == ConfigurationLevel.Run )
            {
                var where = $"'{d.ModelType.FullName}.{p.Name}'";
                if( p.Kind != ConfigurationPropertyKind.Value || p.ValueType == null || !IsRunValueType( p.ValueType ) || (p.IsNullable && p.ValueType.IsValueType) )
                {
                    errors.Add( $"The [Run] property {where} must be a basic value (a number, a boolean, a string, an enum, a TimeSpan or a Guid): a nested model is entered for its own [Run] properties." );
                }
                else if( inCollection )
                {
                    errors.Add( $"The [Run] property {where} is in a list or in a dictionary ('{string.Join( ':', names )}'): a run value has a fixed path." );
                }
                else if( d.ModelType.GetProperty( p.Name, BindingFlags.Public | BindingFlags.Instance ) is not PropertyInfo info
                         || info.GetMethod?.IsPublic != true
                         || info.SetMethod?.IsPublic != true
                         || info.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains( typeof( IsExternalInit ) ) )
                {
                    errors.Add( $"The [Run] property {where} must have a public getter and a public setter (set, not init): its value changes while the application runs." );
                }
                else
                {
                    result.Add( new ConfigurationRunValue( [.. names, p.Name], info.PropertyType ) );
                }
                continue;
            }
            // A nested model (or the models of a list or of a dictionary): entered once on a path.
            if( p.Model is ConfigurationModelDescription nested && entered.Add( nested.ModelType ) )
            {
                Collect( nested, [.. names, p.Name], inCollection || p.Kind != ConfigurationPropertyKind.Model, entered, result, errors );
                entered.Remove( nested.ModelType );
            }
        }
    }

    /// <inheritdoc />
    public override string ToString() => $"{Path} ({ValueType.Name})";
}
