using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

namespace CK.Core;

/// <summary>
/// Finds the configuration of a configurable type (a configurable real object, a configurable singleton, a party feature,
/// a client feature, an option): one configuration per type, a configuration model. Used by the engines, the App builder
/// and the tools, so that the rule is written once.
/// <list type="bullet">
///   <item><b>A model is its own model:</b> a type that is a configuration model (see <see cref="IsModel(Type)"/>) is
///   configured by its own properties, the keys of its section. A configurable real object and a configurable singleton
///   are their own model.</item>
///   <item><b>Its model</b> is designated by its construction: the parameter of its public constructor whose type is a
///   configuration model (at most one, and then the type has one public constructor).</item>
///   <item>A level (<see cref="CompileAttribute"/>, <see cref="InitAttribute"/>, <see cref="RunAttribute"/>) is declared
///   on a property of a model only: on a property of a type that is not a model, it is an error.</item>
///   <item>A real object (<see cref="IRealObject"/>) is configurable only as its own model: a model parameter on a real
///   object that is not a model is an error.</item>
/// </list>
/// </summary>
public static class ConfigurationOwner
{
    /// <summary>
    /// Gets the configuration of a type.
    /// </summary>
    /// <param name="type">The configurable type.</param>
    /// <param name="modelType">
    /// The configuration model type (the type itself when it is a model), or null when the type has no model.
    /// </param>
    /// <param name="error">The error when the declaration is invalid.</param>
    /// <returns>True on success, false when the declaration is invalid.</returns>
    public static bool TryGet( Type type,
                               out Type? modelType,
                               [NotNullWhen( false )] out string? error )
    {
        Throw.CheckNotNullArgument( type );
        error = null;
        // A model is its own model: its decorated properties are the ones of a model.
        if( IsModel( type ) )
        {
            modelType = type;
            return true;
        }
        modelType = null;
        var decorated = type.GetProperties( BindingFlags.Public | BindingFlags.Instance )
                            .FirstOrDefault( p => p.IsDefined( typeof( ConfigurationLevelAttribute ), inherit: true ) );
        if( decorated != null )
        {
            error = $"'{type.FullName}.{decorated.Name}' declares a configuration level ([Compile], [Init], [Run]) but '{type.FullName}' is not a configuration model (an IConfigurationModel): a level is declared on a property of a model only.";
            return false;
        }
        var ctors = type.GetConstructors( BindingFlags.Public | BindingFlags.Instance );
        Type? model = null;
        foreach( var c in ctors )
        {
            var models = c.GetParameters().Where( p => IsModel( p.ParameterType ) ).ToList();
            if( models.Count == 0 ) continue;
            if( models.Count > 1 )
            {
                error = $"The public constructor of '{type.FullName}' has {models.Count} configuration model parameters ('{string.Join( "', '", models.Select( p => p.Name ) )}'): a configurable type has one configuration.";
                return false;
            }
            if( ctors.Length > 1 )
            {
                error = $"'{type.FullName}' has {ctors.Length} public constructors: the one that takes its configuration model ('{models[0].ParameterType.FullName}') must be its only public constructor.";
                return false;
            }
            model = models[0].ParameterType;
        }
        if( model != null && typeof( IRealObject ).IsAssignableFrom( type ) )
        {
            error = $"'{type.FullName}' is a real object that is not a configuration model and has a configuration model parameter ('{model.FullName}'): a real object is configurable only as its own model (an IConfigurationModel).";
            return false;
        }
        modelType = model;
        return true;
    }

    /// <summary>
    /// Gets whether a type is a configuration model: a concrete class that implements <see cref="IConfigurationModel"/>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if the type is a configuration model.</returns>
    public static bool IsModel( Type type ) => type.IsClass && !type.IsAbstract && typeof( IConfigurationModel ).IsAssignableFrom( type );
}
