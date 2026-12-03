using CK.Core;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Shouldly;
using System.Linq;

namespace CK.ConfigurationReader.Tests;

/// <summary>
/// The section of a model (an entry, a nested model) may be a scalar: <c>true</c> (the model with its defaults) or
/// <c>false</c> (no entry, the default of a nested model). Any other scalar is a problem.
/// </summary>
[TestFixture]
public class ScalarSectionTests
{
    static UserMessageCollector Collector() => new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );

    static string[] Messages( UserMessageCollector c, UserMessageLevel level ) => c.UserMessages.Where( m => m.Level == level ).Select( m => m.Text ).ToArray();

    static ImmutableConfigurationSection Root( string json ) => ImmutableConfigurationSection.CreateFromJson( "R", json );

    [Test]
    public void an_entry_is_true_false_or_a_section()
    {
        var root = Root( """
            {
              "Defaults": { "Catalog": { "A": { "Count": 1 }, "B": { "Count": 2 }, "C": true } },
              "Local": { "Catalog": { "A": true, "B": false, "D": true } }
            }
            """ );
        var c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( root.GetSection( "Local" ), "Catalog", c, allowDefaults: true, out var m )
                                .ShouldBeTrue( string.Join( ", ", Messages( c, UserMessageLevel.Error ) ) );
        // true: the entry with its defaults (the farther levels complete it); false: no entry (it removes "B").
        m.ShouldNotBeNull().Items.Keys.ShouldBe( ["A", "C", "D"], ignoreOrder: true );
        m.Items["A"].Count.ShouldBe( 1 );
        m.Items["C"].Count.ShouldBe( 0 );
        m.Items["D"].Count.ShouldBe( 0 );
    }

    [Test]
    public void an_entry_that_is_another_scalar_is_a_problem()
    {
        var root = Root( """{ "Catalog": { "A": 3, "B": { "Count": 2 } } }""" );
        var c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( root, "Catalog", c, allowDefaults: false, out _ ).ShouldBeFalse();
        Messages( c, UserMessageLevel.Error ).ShouldBe( ["'R:Catalog:A' must be a section, true or false."] );
        // Lenient: a warning, the entry is dropped.
        c = Collector();
        var d = ConfigurationModelDescription.Get( typeof( CatalogModel ) );
        var lenient = (CatalogModel?)ConfigurationModelReader.TryRead( d, [root.GetSection( "Catalog" )], "R:Catalog", c, lenient: true );
        lenient.ShouldNotBeNull().Items.Keys.ShouldBe( ["B"] );
        Messages( c, UserMessageLevel.Warn ).ShouldHaveSingleItem().ShouldStartWith( "'R:Catalog:A' must be a section, true or false." );
    }

    [Test]
    public void an_empty_value_is_an_empty_section()
    {
        // The .NET configuration represents an empty object ({}) by an empty value: it is a section, not a scalar.
        var builder = new ConfigurationBuilder();
        builder.AddInMemoryCollection( [new( "R:Catalog:A", "" ), new( "R:Catalog:B:Count", "2" ), new( "R:B:Address", "a" ), new( "R:B:Nested", "" )] );
        var root = new ImmutableConfigurationSection( builder.Build().GetSection( "R" ) );
        var c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( root, "Catalog", c, allowDefaults: false, out var m ).ShouldBeTrue( string.Join( ", ", Messages( c, UserMessageLevel.Error ) ) );
        m.ShouldNotBeNull().Items.Keys.ShouldBe( ["A", "B"], ignoreOrder: true );
        c = Collector();
        ConfigurationModelReader.TryRead<BuildModel>( root, "B", c, allowDefaults: false, out var b ).ShouldBeTrue( string.Join( ", ", Messages( c, UserMessageLevel.Error ) ) );
        b.ShouldNotBeNull().Nested.ShouldNotBeNull().Port.ShouldBe( 80 );
    }

    [Test]
    public void a_dictionary_of_models_follows_the_same_rule()
    {
        var root = Root( """{ "Root": { "Schemes": { "A": false, "B": 3 } } }""" );
        var c = Collector();
        ConfigurationModelReader.TryRead<RootModel>( root, "Root", c, allowDefaults: false, out _ ).ShouldBeFalse();
        Messages( c, UserMessageLevel.Error ).ShouldBe( ["'R:Root:Schemes:B' must be a section, true or false."] );
    }

    [Test]
    public void a_nested_model_is_true_false_or_a_section()
    {
        var c = Collector();
        ConfigurationModelReader.TryRead<BuildModel>( Root( """{ "B": { "Address": "a", "Nested": true } }""" ), "B", c, allowDefaults: false, out var m )
                                .ShouldBeTrue( string.Join( ", ", Messages( c, UserMessageLevel.Error ) ) );
        m.ShouldNotBeNull().Nested.ShouldNotBeNull().Port.ShouldBe( 80 );

        c = Collector();
        ConfigurationModelReader.TryRead<BuildModel>( Root( """{ "B": { "Address": "a", "Nested": false } }""" ), "B", c, allowDefaults: false, out m )
                                .ShouldBeTrue( string.Join( ", ", Messages( c, UserMessageLevel.Error ) ) );
        m.ShouldNotBeNull().Nested.ShouldBeNull();

        c = Collector();
        ConfigurationModelReader.TryRead<BuildModel>( Root( """{ "B": { "Address": "a", "Nested": 3 } }""" ), "B", c, allowDefaults: false, out _ ).ShouldBeFalse();
        Messages( c, UserMessageLevel.Error ).ShouldBe( ["'R:B:Nested' must be a section, true or false."] );

        // The Compile view reads it the same way.
        c = Collector();
        ConfigurationModelReader.TryReadCompileView<BuildModel>( [Root( """{ "B": { "Nested": false } }""" ).GetSection( "B" )], "R:B", c, out m ).ShouldBeTrue();
        m.ShouldNotBeNull().Nested.ShouldBeNull();
        c = Collector();
        ConfigurationModelReader.TryReadCompileView<BuildModel>( [Root( """{ "B": { "Nested": true } }""" ).GetSection( "B" )], "R:B", c, out m ).ShouldBeTrue();
        m.ShouldNotBeNull().Nested.ShouldNotBeNull().Port.ShouldBe( 80 );
    }

    [Test]
    public void the_schema_of_a_model_accepts_true_and_false()
    {
        var schema = ConfigurationModelSchema.ToJsonSchema( ConfigurationModelDescription.Get( typeof( CatalogModel ) ) );
        schema["type"]!.AsArray().Select( n => n!.GetValue<string>() ).ShouldBe( ["object", "boolean"] );
        schema["$defs"]![typeof( ItemModel ).FullName!]!["type"]!.AsArray().Select( n => n!.GetValue<string>() ).ShouldBe( ["object", "boolean"] );
    }

    [Test]
    public void the_section_of_the_model_itself_follows_the_same_rule()
    {
        var c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( Root( """{ "Catalog": true }""" ), "Catalog", c, allowDefaults: false, out var m ).ShouldBeTrue();
        m.ShouldNotBeNull().Items.ShouldBeEmpty();
        c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( Root( """{ "Catalog": "yes" }""" ), "Catalog", c, allowDefaults: false, out _ ).ShouldBeFalse();
        Messages( c, UserMessageLevel.Error ).ShouldBe( ["'R:Catalog' must be a section, true or false."] );
    }
}
