using Microsoft.Extensions.Configuration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace CK.Core;

/// <summary>
/// The slots of a configuration model (the type of its <see cref="ConfigurationSectionKindsAttribute"/> property): the keys of
/// the model's own section that the model doesn't describe, by key (case insensitive). A slot is <c>true</c>,
/// <c>false</c> or a section: the configuration of a configurable type whose <see cref="IConfigurableTypeAttribute.ParentSectionKind"/>
/// is one of the slot kinds, read by the owner of the model (a party reads its features), never by the model itself.
/// <para>
/// The <see cref="Owner"/> is the model's own section: the anchor of the reading of a slot
/// (<see cref="ConfigurationModelReader.TryRead(ConfigurationModelDescription, ImmutableConfigurationSection, string, UserMessageCollector, bool, ConfigurationAccessTracker?, IEnumerable{string}?, bool, bool, ConfigurationAccessTracker?)"/>
/// with the slot key as its path): a slot that is <c>true</c>, or a section, is completed by the <c>"Defaults"</c>
/// above the owner.
/// </para>
/// </summary>
public sealed class ConfigurationSlots : IReadOnlyDictionary<string, IConfigurationSection>
{
    readonly Dictionary<string, ImmutableConfigurationSection> _slots;

    /// <summary>
    /// The slots of a model that has not been read from a configuration (created by code): no slot and no owner.
    /// </summary>
    public static readonly ConfigurationSlots Empty = new ConfigurationSlots( null, [] );

    /// <summary>
    /// Initializes new slots.
    /// </summary>
    /// <param name="owner">The model's own section (the anchor of the reading of the slots). Null for a model created by code.</param>
    /// <param name="slots">The sections of the slots: their key is the slot key.</param>
    public ConfigurationSlots( ImmutableConfigurationSection? owner, IEnumerable<ImmutableConfigurationSection> slots )
    {
        Throw.CheckNotNullArgument( slots );
        Owner = owner;
        _slots = new Dictionary<string, ImmutableConfigurationSection>( StringComparer.OrdinalIgnoreCase );
        foreach( var s in slots ) _slots.Add( s.Key, s );
    }

    /// <summary>
    /// Gets the model's own section: the anchor of the reading of the slots (with its lookup parents, the
    /// <c>"Defaults"</c> above it are found). Null for a model created by code.
    /// </summary>
    public ImmutableConfigurationSection? Owner { get; }

    /// <summary>
    /// Gets the section of a slot.
    /// </summary>
    /// <param name="key">The slot key.</param>
    /// <returns>The section of the slot (its value is <c>"true"</c>, <c>"false"</c> or it has children), or null.</returns>
    public ImmutableConfigurationSection? TryGetSlot( string key ) => _slots.GetValueOrDefault( key );

    /// <inheritdoc />
    public IConfigurationSection this[string key] => _slots[key];

    /// <inheritdoc />
    public IEnumerable<string> Keys => _slots.Keys;

    /// <inheritdoc />
    public IEnumerable<IConfigurationSection> Values => _slots.Values;

    /// <inheritdoc />
    public int Count => _slots.Count;

    /// <inheritdoc />
    public bool ContainsKey( string key ) => _slots.ContainsKey( key );

    /// <inheritdoc />
    public bool TryGetValue( string key, [MaybeNullWhen( false )] out IConfigurationSection value )
    {
        if( _slots.TryGetValue( key, out var s ) )
        {
            value = s;
            return true;
        }
        value = null;
        return false;
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, IConfigurationSection>> GetEnumerator()
        => _slots.Select( kv => new KeyValuePair<string, IConfigurationSection>( kv.Key, kv.Value ) ).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public override string ToString() => $"{Owner?.Path ?? "(no section)"}: {string.Join( ", ", _slots.Keys )}";
}
