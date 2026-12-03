using CK.Core;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using System.Text;
using static CK.Testing.MonitorTestHelper;

namespace CK.ConfigurationReader.Tests;

[TestFixture]
public class EntriesTests
{
    static UserMessageCollector Collector() => new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );

    static string[] Errors( UserMessageCollector c ) => c.UserMessages.Where( m => m.Level == UserMessageLevel.Error ).Select( m => m.Text ).ToArray();

    static ImmutableConfigurationSection Root( string json ) => ImmutableConfigurationSection.CreateFromJson( "AppIdentity", json );

    [Test]
    public void the_entries_receive_the_undescribed_keys_of_the_own_section()
    {
        var d = ConfigurationModelDescription.Get( typeof( ClientsModel ) );
        var entries = d.Entries.ShouldNotBeNull();
        entries.Name.ShouldBe( "Clients" );
        entries.Kind.ShouldBe( ConfigurationPropertyKind.Entries );
        entries.Model.ShouldNotBeNull().ModelType.ShouldBe( typeof( ClientModel ) );
        // The entries property is no key.
        d.Find( "Clients" ).ShouldBeNull();
        d.CanHaveDefaults.ShouldBeTrue();

        var root = Root( """
            {
              "Local": {
                "PartyClient": {
                  "App": { "Types": [ "A", "B" ], "TypeScript": true, "NgApp": { "Port": 4200 } },
                  "MiniApp": { "TypeScript": true }
                }
              }
            }
            """ );
        var c = Collector();
        ConfigurationModelReader.TryRead<ClientsModel>( root, "Local:PartyClient", c, allowDefaults: true, out var m ).ShouldBeTrue( string.Join( ", ", Errors( c ) ) );
        m.ShouldNotBeNull().Clients.Keys.ShouldBe( ["App", "MiniApp"], ignoreOrder: true );
        var app = m.Clients["app"];
        app.Types.ShouldBe( ["A", "B"] );
        app.Features.Keys.ShouldBe( ["TypeScript", "NgApp"], ignoreOrder: true );
        // The owner of the slots of an entry is the entry's own section.
        app.Features.Owner.ShouldNotBeNull().Path.ShouldBe( "AppIdentity:Local:PartyClient:App" );
        m.Clients["MiniApp"].Features.Keys.ShouldBe( ["TypeScript"] );
        Errors( c ).ShouldBeEmpty();
    }

    [Test]
    public void NoDefaults_entries_are_read_on_the_own_section_only()
    {
        // "Defaults:PartyClient" is above "Local:PartyClient": an entry there is an error (a party declares its own clients).
        var root = Root( """
            {
              "Defaults": { "PartyClient": { "Other": { "TypeScript": true } } },
              "Local": { "PartyClient": { "App": { "TypeScript": true } } }
            }
            """ );
        var c = Collector();
        ConfigurationModelReader.TryRead<ClientsModel>( root.GetSection( "Local" ), "PartyClient", c, allowDefaults: true, out _ ).ShouldBeFalse();
        Errors( c ).ShouldContain( e => e.Contains( "'AppIdentity:Defaults:PartyClient:Other' can't be set here: 'Clients' is read on its owner's own section only" ) );
    }

    [Test]
    public void the_entries_are_completed_by_the_layers_above_entry_by_entry()
    {
        // As a dictionary of models: the union of the entries of the layers, each entry key by key.
        var root = Root( """
            {
              "Defaults": { "Catalog": { "Title": "T", "A": { "Count": 1, "Name": "a" }, "B": { "Count": 2 } } },
              "Local": { "Catalog": { "A": { "Count": 10 } } }
            }
            """ );
        var c = Collector();
        var anchor = root.GetSection( "Local" );
        ConfigurationModelReader.TryRead<CatalogModel>( anchor, "Catalog", c, allowDefaults: true, out var m ).ShouldBeTrue( string.Join( ", ", Errors( c ) ) );
        m.ShouldNotBeNull().Title.ShouldBe( "T" );
        m.Items.Keys.ShouldBe( ["A", "B"], ignoreOrder: true );
        m.Items["A"].Count.ShouldBe( 10 );
        m.Items["A"].Name.ShouldBe( "a" );
        m.Items["B"].Count.ShouldBe( 2 );
        // A described key is never an entry, an entry is checked by its model.
        var bad = Root( """{ "Catalog": { "Title": "T", "A": { "Countt": 1 } } }""" );
        ConfigurationModelReader.TryRead<CatalogModel>( bad, "Catalog", c, allowDefaults: false, out _ ).ShouldBeFalse();
        Errors( c ).ShouldContain( e => e.Contains( "Unknown key 'AppIdentity:Catalog:A:Countt'" ) );
    }

    [Test]
    public void the_entries_declaration_is_checked()
    {
        ConfigurationModelDescription.TryGet( typeof( BadEntriesTypeModel ), out _, out var error ).ShouldBeFalse();
        error.ShouldContain( "must be an IReadOnlyDictionary<string, TModel> of a configuration model" );
        ConfigurationModelDescription.TryGet( typeof( EntriesAndSlotsModel ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "has entries ('Items') and slots ('Features'): a model has one or the other." );
        ConfigurationModelDescription.TryGet( typeof( TwoEntriesModel ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "has 2 entries properties ('A', 'B'): a model has at most one." );
    }

    [Test]
    public void the_JSON_Schema_and_the_secret_paths_of_a_model_with_entries()
    {
        var d = ConfigurationModelDescription.Get( typeof( CatalogModel ) );
        var schema = ConfigurationModelSchema.ToJsonSchema( d );
        TestHelper.Monitor.Info( schema.ToJsonString() );
        schema["x-ck-entries"]!.GetValue<bool>().ShouldBeTrue();
        schema["additionalProperties"]!["$ref"]!.GetValue<string>().ShouldEndWith( "ItemModel" );
        var props = schema["properties"]!.AsObject();
        props.ContainsKey( "Items" ).ShouldBeFalse();
        props.ContainsKey( "Title" ).ShouldBeTrue();
        props["Defaults"]!["x-ck-defaults"]!.GetValue<bool>().ShouldBeTrue();
        // An entry is "*" below the section: the entries property is no key.
        d.GetSecretPaths().ShouldBe( ["*:Key"] );
    }

    [Test]
    public void the_markdown_of_the_entries_is_their_names()
    {
        var c = Collector();
        ConfigurationModelReader.TryRead<CatalogModel>( Root( """{ "Catalog": { "A": { "Count": 1 }, "B": { "Count": 2 } } }""" ), "Catalog", c, allowDefaults: false, out var m ).ShouldBeTrue();
        var b = new StringBuilder();
        ConfigurationModelMarkdown.AppendTable( b, ConfigurationModelDescription.Get( typeof( CatalogModel ) ), m!, null );
        b.ToString().ShouldContain( "| Items | `A`, `B` |" );
    }
}
