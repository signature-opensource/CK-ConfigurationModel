using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace CK.Core;

/// <summary>
/// Finds the configuration of a configurable type (an aspect, a party feature, a client feature, an option, a singleton):
/// one configuration per type, its model or its own properties. Used by the engines, the App builder and the tools, so
/// that the rule is written once.
/// <list type="bullet">
///   <item><b>Its model</b> is designated by its construction: the parameter of its public constructor whose type is a
///   <see cref="ConfigurationModelAttribute"/> class (at most one, and then the type has one public constructor). For a
///   real object (no public constructor, built by the generated code), the parameter of its <c>StObjConstruct</c>
///   method.</item>
///   <item><b>Its own properties:</b> its public instance properties that carry a level (<see cref="CompileAttribute"/>,
///   <see cref="InitAttribute"/>, <see cref="RunAttribute"/>).</item>
///   <item>Not both: a type described by a model has no decorated property.</item>
/// </list>
/// </summary>
public static class ConfigurationOwner
{
    /// <summary>
    /// The name of the construction method of a real object.
    /// </summary>
    public const string StObjConstructMethodName = "StObjConstruct";

    /// <summary>
    /// Gets the configuration of a type.
    /// </summary>
    /// <param name="type">The configurable type.</param>
    /// <param name="modelType">The configuration model type, or null when the type has no model.</param>
    /// <param name="hasOwnProperties">True when the configuration of the type is its own decorated properties.</param>
    /// <param name="error">The error when the declaration is invalid.</param>
    /// <returns>True on success, false when the declaration is invalid.</returns>
    public static bool TryGet( Type type,
                               out Type? modelType,
                               out bool hasOwnProperties,
                               [NotNullWhen( false )] out string? error )
    {
        Throw.CheckNotNullArgument( type );
        modelType = null;
        error = null;
        hasOwnProperties = type.GetProperties( BindingFlags.Public | BindingFlags.Instance )
                               .Any( p => p.IsDefined( typeof( ConfigurationLevelAttribute ), inherit: true ) );
        var ctors = type.GetConstructors( BindingFlags.Public | BindingFlags.Instance );
        var construct = type.GetMethod( StObjConstructMethodName,
                                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly );
        // A real object is configured by the parameters of its StObjConstruct (it has no public constructor).
        var candidates = construct != null
                            ? [construct]
                            : ctors.Cast<MethodBase>().ToArray();
        string where = construct != null ? $"'{StObjConstructMethodName}' method" : "public constructor";
        foreach( var m in candidates )
        {
            var models = m.GetParameters().Where( p => IsModel( p.ParameterType ) ).ToList();
            if( models.Count == 0 ) continue;
            if( models.Count > 1 )
            {
                error = $"The {where} of '{type.FullName}' has {models.Count} configuration model parameters ('{string.Join( "', '", models.Select( p => p.Name ) )}'): a configurable type has one configuration.";
                return false;
            }
            if( construct == null && ctors.Length > 1 )
            {
                error = $"'{type.FullName}' has {ctors.Length} public constructors: the one that takes its configuration model ('{models[0].ParameterType.FullName}') must be its only public constructor.";
                return false;
            }
            modelType = models[0].ParameterType;
        }
        if( modelType != null && hasOwnProperties )
        {
            error = $"'{type.FullName}' has a configuration model ('{modelType.FullName}') and its own configuration properties ([Compile], [Init], [Run]): a configurable type has one configuration, the model or its properties.";
            modelType = null;
            hasOwnProperties = false;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Gets whether a type is a configuration model: a concrete class that carries <see cref="ConfigurationModelAttribute"/>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if the type is a configuration model.</returns>
    public static bool IsModel( Type type ) => type.IsClass && !type.IsAbstract && type.IsDefined( typeof( ConfigurationModelAttribute ), inherit: false );
}
