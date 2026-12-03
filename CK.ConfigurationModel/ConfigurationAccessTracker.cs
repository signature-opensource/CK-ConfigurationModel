using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;

namespace CK.Core;

/// <summary>
/// Tracks the configuration paths that the readings took a value from, to find the values of the <c>"Defaults"</c>
/// that nobody read: a misspelled key, a key that names no component, a value that every section overrides.
/// <para>
/// The reader (<see cref="ConfigurationModelReader"/>, with <c>allowDefaults</c>, and its <see cref="ConfigurationModelReader.ReadKey"/>)
/// feeds it with the sections it takes a value from: a value, a list taken whole (its items are accessed), an opaque section
/// (its content is accessed), an entry of a dictionary of values. A nested model is read key by key: only the keys it reads
/// are accessed. A value shadowed by a nearer one is not accessed. An enumeration is no access.
/// </para>
/// <para>
/// At the end of the readings (the start of the application), <see cref="GetUnaccessedDefaults"/> gives the values of
/// the <c>"Defaults"</c> sections (at any level) that were not accessed: each one is reported once, whatever the number of
/// sections that could pull it. This is thread safe.
/// </para>
/// </summary>
public sealed class ConfigurationAccessTracker
{
    readonly HashSet<string> _accessed = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

    /// <summary>
    /// Records that a value has been taken from a section: the section and everything below it are accessed.
    /// </summary>
    /// <param name="section">The section that has been read.</param>
    public void Track( ImmutableConfigurationSection section )
    {
        Throw.CheckNotNullArgument( section );
        lock( _accessed ) _accessed.Add( section.Path );
    }

    /// <summary>
    /// Gets whether a path has been accessed: it, or a section above it, has been read.
    /// </summary>
    /// <param name="path">The configuration path.</param>
    /// <returns>True when the path has been accessed.</returns>
    public bool IsAccessed( string path )
    {
        Throw.CheckNotNullArgument( path );
        lock( _accessed )
        {
            string? p = path;
            while( !string.IsNullOrEmpty( p ) )
            {
                if( _accessed.Contains( p ) ) return true;
                p = ConfigurationPath.GetParentPath( p );
            }
            return false;
        }
    }

    /// <summary>
    /// Gets the paths of the values (the leaves) of the <see cref="ConfigurationSectionExtension.DefaultsKey"/> sections
    /// below a section (at any level) that have not been accessed, in their order in the configuration.
    /// </summary>
    /// <param name="root">The section that contains the read sections and their "Defaults".</param>
    /// <returns>The paths of the values that nobody read.</returns>
    public IReadOnlyList<string> GetUnaccessedDefaults( ImmutableConfigurationSection root )
    {
        Throw.CheckNotNullArgument( root );
        var result = new List<string>();
        Visit( root, inDefaults: false, isDefaults: false );
        return result;

        void Visit( ImmutableConfigurationSection s, bool inDefaults, bool isDefaults )
        {
            bool hasChildren = false;
            foreach( var c in s.GetChildren() )
            {
                hasChildren = true;
                bool cIsDefaults = !inDefaults && c.Key.Equals( ConfigurationSectionExtension.DefaultsKey, StringComparison.OrdinalIgnoreCase );
                bool cInDefaults = inDefaults || cIsDefaults;
                // A "SealedSection" is a directive of the readers, never an unread value.
                if( cInDefaults && c.Key.Equals( ConfigurationModelReader.SealedSectionKey, StringComparison.OrdinalIgnoreCase ) ) continue;
                // Nothing below an accessed section can be unaccessed.
                if( cInDefaults && IsAccessed( c.Path ) ) continue;
                Visit( c, cInDefaults, cIsDefaults );
            }
            // A value or an empty section (an empty list or object) of a "Defaults" (an empty "Defaults" holds nothing).
            if( inDefaults && !isDefaults && !hasChildren ) result.Add( s.Path );
        }
    }
}
