using CK.Core;
using NUnit.Framework;
using Shouldly;
using System;
using System.Linq;
using static CK.Testing.MonitorTestHelper;

namespace CK.ConfigurationReader.Tests;

[TestFixture]
public class SlotsAndDefaultsTests
{
    static UserMessageCollector Collector() => new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );

    static string[] Errors( UserMessageCollector c ) => c.UserMessages.Where( m => m.Level == UserMessageLevel.Error ).Select( m => m.Text ).ToArray();

    // The configuration of a host: the "AppIdentity" singleton, its "Defaults", its parties.
    static ImmutableConfigurationSection Root( string json ) => ImmutableConfigurationSection.CreateFromJson( "AppIdentity", json );

    [Test]
    public void the_slots_receive_the_undescribed_keys_of_the_own_section()
    {
        var d = ConfigurationModelDescription.Get( typeof( PartyModel ) );
        var slots = d.Slots.ShouldNotBeNull();
        slots.Name.ShouldBe( "Features" );
        slots.SectionKinds.ShouldBe( ["Party", "Local"] );
        // The slots property is no key.
        d.Find( "Features" ).ShouldBeNull();
        d.CanHaveDefaults.ShouldBeTrue();

        var root = Root( """
            {
              "Defaults": { "HttpEndpoint": { "Port": 8080 } },
              "Local": { "PublicUrl": "https://example.com", "HttpEndpoint": { "Urls": ["c"] }, "CKey": true, "Metrics": false, "Defaults": { "X": 1 } }
            }
            """ );
        var c = Collector();
        // The structure is read without the "Defaults": "Defaults" is a reserved key, neither unknown nor a slot.
        ConfigurationModelReader.TryRead<PartyModel>( root, "Local", c, allowDefaults: false, out var m ).ShouldBeTrue( string.Join( ", ", Errors( c ) ) );
        m.ShouldNotBeNull().PublicUrl.ShouldBe( new Uri( "https://example.com" ) );
        m.Features.Keys.ShouldBe( ["HttpEndpoint", "CKey", "Metrics"], ignoreOrder: true );
        var owner = m.Features.Owner.ShouldNotBeNull();
        owner.Path.ShouldBe( "AppIdentity:Local" );
        m.Features.TryGetSlot( "ckey" ).ShouldNotBeNull().Value.ShouldBe( "True" );
        // A JSON boolean is written by .NET (bool.ToString).
        m.Features["Metrics"].Value.ShouldBe( "False" );

        // The owner reads a slot from the party (the anchor), with the "Defaults" above it.
        var e = (EndpointModel?)ConfigurationModelReader.TryRead( ConfigurationModelDescription.Get( typeof( EndpointModel ) ),
                                                                   owner,
                                                                   "HttpEndpoint",
                                                                   c,
                                                                   allowDefaults: true );
        e.ShouldNotBeNull().Urls.ShouldBe( ["c"] );
        e.Port.ShouldBe( 8080 );
        // A slot that is "true" takes the "Defaults" (here, the model's defaults: no "CKey" in the "Defaults").
        ConfigurationModelReader.TryRead<EndpointModel>( owner, "CKey", c, allowDefaults: true, out var k ).ShouldBeTrue();
        k.ShouldNotBeNull().Port.ShouldBe( 80 );

        // A model without section: empty slots whose owner is the (missing) section, with its lookup parents.
        ConfigurationModelReader.TryRead<PartyModel>( root, "Tenant", c, allowDefaults: false, out var none ).ShouldBeTrue();
        none.ShouldNotBeNull().Features.Count.ShouldBe( 0 );
        none.Features.Owner.ShouldNotBeNull().Path.ShouldBe( "AppIdentity:Tenant" );
        Errors( c ).ShouldBeEmpty();
    }

    [Test]
    public void a_nested_model_with_slots_is_read_without_its_section()
    {
        // The slots' owner is the anchor of the readings of the slots: a party without section still pulls the "Defaults".
        var root = Root( """{ "Name": "Back", "Defaults": { "HttpEndpoint": { "Port": 8080 } } }""" );
        var c = Collector();
        ConfigurationModelReader.TryRead<HostModel>( [root], "AppIdentity", c, out var host ).ShouldBeTrue( string.Join( ", ", Errors( c ) ) );
        var local = host.ShouldNotBeNull().Local.ShouldNotBeNull();
        local.Features.Count.ShouldBe( 0 );
        var owner = local.Features.Owner.ShouldNotBeNull();
        owner.Path.ShouldBe( "AppIdentity:Local" );
        ConfigurationModelReader.TryRead<EndpointModel>( owner, "HttpEndpoint", c, allowDefaults: true, out var e ).ShouldBeTrue();
        e.ShouldNotBeNull().Port.ShouldBe( 8080 );
        // A nested model without slots and without section keeps its initializer.
        host.Endpoint.ShouldBeNull();
        Errors( c ).ShouldBeEmpty();
    }

    [Test]
    public void the_defaults_are_pulled_from_the_ancestors_of_the_anchor_by_the_rules_of_the_kinds()
    {
        var root = Root( """
            {
              "Defaults": { "HttpEndpoint": { "Urls": ["a", "b"], "Thing": true, "Port": 1 } },
              "Tenants": {
                "Acme": {
                  "Defaults": { "HttpEndpoint": { "Port": 2 } },
                  "Local": { "HttpEndpoint": { "Urls": ["c"] } }
                }
              },
              "Local": { "HttpEndpoint": { "Urls": ["c"] } }
            }
            """ );
        var tenantParty = root.GetRequiredSection( "Tenants:Acme:Local" );
        ConfigurationModelReader.GetSectionAndDefaults( tenantParty, "HttpEndpoint", allowDefaults: true )
                                .Select( l => l?.Path )
                                .ShouldBe( ["AppIdentity:Tenants:Acme:Local:HttpEndpoint", "AppIdentity:Tenants:Acme:Defaults:HttpEndpoint", "AppIdentity:Defaults:HttpEndpoint"] );
        var c = Collector();
        // A list is taken whole from the nearest layer, a value from the nearest layer, key by key.
        ConfigurationModelReader.TryRead<EndpointModel>( tenantParty, "HttpEndpoint", c, allowDefaults: true, out var m ).ShouldBeTrue();
        m.ShouldNotBeNull().Urls.ShouldBe( ["c"] );
        m.Thing.ShouldBeTrue();
        m.Port.ShouldBe( 2 );

        // Without the defaults: the own section only.
        ConfigurationModelReader.TryRead<EndpointModel>( tenantParty, "HttpEndpoint", c, allowDefaults: false, out m ).ShouldBeTrue();
        m.ShouldNotBeNull().Thing.ShouldBeFalse();
        m.Port.ShouldBe( 80 );

        // The anchor's own "Defaults" is not above its keys: reading the root party from "AppIdentity" finds nothing above.
        ConfigurationModelReader.GetSectionAndDefaults( root, "Local:HttpEndpoint", allowDefaults: true ).Count.ShouldBe( 1 );

        // The raw value: the nearest layer and where it has been found.
        ConfigurationModelReader.ReadKey( tenantParty, "HttpEndpoint:Thing", allowDefaults: true ).ShouldBe( ("True", "AppIdentity:Defaults:HttpEndpoint:Thing") );
        ConfigurationModelReader.ReadKey( tenantParty, "HttpEndpoint:Thing", allowDefaults: false ).ShouldBe( (null, null) );
        ConfigurationModelReader.ReadKey( tenantParty, "HttpEndpoint", allowDefaults: true ).ShouldBe( (null, "AppIdentity:Tenants:Acme:Local:HttpEndpoint") );
        Errors( c ).ShouldBeEmpty();
    }

    [Test]
    public void the_own_section_is_checked_the_defaults_are_checked_by_the_accesses()
    {
        var root = Root( """
            {
              "Defaults": {
                "HttpEndpoint": { "Urls": ["a", "b"], "Thing": true, "Typo": 1, "Passkey": { "RpId": "example.com", "Nope": 2 } },
                "Unknown": { "X": 1 },
                "Flag": true
              },
              "Local": { "HttpEndpoint": { "Urls": ["c"], "Port": 3 } },
              "Other": { "HttpEndpoint": { "Urls": ["d"], "Bad": 4 } }
            }
            """ );
        var tracker = new ConfigurationAccessTracker();
        var c = Collector();
        // An unknown key of a "Defaults" is no error of the reading.
        ConfigurationModelReader.TryRead<EndpointModel>( root.GetSection( "Local" ), "HttpEndpoint", c, allowDefaults: true, out var m, tracker ).ShouldBeTrue();
        m.ShouldNotBeNull().Passkey.ShouldNotBeNull().RpId.ShouldBe( "example.com" );
        Errors( c ).ShouldBeEmpty();
        // An unknown key of the own section is.
        ConfigurationModelReader.TryRead<EndpointModel>( root.GetSection( "Other" ), "HttpEndpoint", c, allowDefaults: true, out _, tracker ).ShouldBeFalse();
        Errors( c ).ShouldBe( ["Unknown key 'AppIdentity:Other:HttpEndpoint:Bad': the keys of 'AppIdentity:Other:HttpEndpoint' are Urls, Thing, Port, Passkey."] );

        // At the end of the readings, once: the shadowed list, the unread keys, the keys that nobody pulled.
        tracker.GetUnaccessedDefaults( root ).ShouldBe( ["AppIdentity:Defaults:HttpEndpoint:Urls:0",
                                                         "AppIdentity:Defaults:HttpEndpoint:Urls:1",
                                                         "AppIdentity:Defaults:HttpEndpoint:Typo",
                                                         "AppIdentity:Defaults:HttpEndpoint:Passkey:Nope",
                                                         "AppIdentity:Defaults:Unknown:X",
                                                         "AppIdentity:Defaults:Flag"], ignoreOrder: true );
        tracker.IsAccessed( "AppIdentity:Defaults:HttpEndpoint:Thing" ).ShouldBeTrue();

        // A raw read accesses its value.
        ConfigurationModelReader.ReadKey( root.GetSection( "Local" ), "Flag", allowDefaults: true, tracker ).ShouldBe( ("True", "AppIdentity:Defaults:Flag") );
        tracker.GetUnaccessedDefaults( root ).ShouldNotContain( "AppIdentity:Defaults:Flag" );

        // A list taken whole accesses its items.
        var other = Root( """{ "Defaults": { "HttpEndpoint": { "Urls": ["a", "b"] } } }""" );
        var t2 = new ConfigurationAccessTracker();
        ConfigurationModelReader.TryRead<EndpointModel>( other.GetSection( "Local" ), "HttpEndpoint", c, allowDefaults: true, out m, t2 ).ShouldBeTrue();
        m.ShouldNotBeNull().Urls.ShouldBe( ["a", "b"] );
        t2.GetUnaccessedDefaults( other ).ShouldBeEmpty();

        // The reading of explicit layers is tracked too (the options of a component).
        var t3 = new ConfigurationAccessTracker();
        var layers = ConfigurationModelReader.GetSectionAndDefaults( other.GetSection( "Local" ), "HttpEndpoint", allowDefaults: true );
        ConfigurationModelReader.TryRead( ConfigurationModelDescription.Get( typeof( EndpointModel ) ), layers, "AppIdentity:Local:HttpEndpoint", c, tracker: t3 ).ShouldNotBeNull();
        t3.GetUnaccessedDefaults( other ).ShouldBeEmpty();
        new ConfigurationAccessTracker().GetUnaccessedDefaults( other ).ShouldBe( ["AppIdentity:Defaults:HttpEndpoint:Urls:0", "AppIdentity:Defaults:HttpEndpoint:Urls:1"] );
    }

    [Test]
    public void a_NoDefaults_value_in_a_Defaults_is_an_error()
    {
        // The public URL is one party's: a "Defaults" can't set it.
        var root = Root( """{ "Defaults": { "Local": { "PublicUrl": "https://example.com" } }, "Tenants": { "Acme": { "DomainName": "X" } } }""" );
        var c = Collector();
        ConfigurationModelReader.TryRead<PartyModel>( root.GetSection( "Tenants:Acme" ), "Local", c, allowDefaults: true, out _ ).ShouldBeFalse();
        Errors( c ).ShouldHaveSingleItem().ShouldContain( "'PublicUrl' is read on its owner's own section only" );
    }

    [Test]
    public void the_slots_declaration_is_checked()
    {
        ConfigurationModelDescription.TryGet( typeof( BadSlotsTypeModel ), out _, out var error ).ShouldBeFalse();
        error.ShouldContain( "must be a ConfigurationSlots decorated with [ConfigurationSectionKinds( kinds )]" );
        ConfigurationModelDescription.TryGet( typeof( UndeclaredSlotsModel ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "must be a ConfigurationSlots decorated with [ConfigurationSectionKinds( kinds )]" );
        ConfigurationModelDescription.TryGet( typeof( TwoSlotsModel ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "has 2 slots properties ('A', 'B'): a model has at most one." );
        ConfigurationModelDescription.TryGet( typeof( DefaultsKeyModel ), out _, out error ).ShouldBeFalse();
        error.ShouldContain( "\"Defaults\" is a reserved key" );
    }

    [Test]
    public void the_JSON_Schema_of_a_model_with_slots()
    {
        var schema = ConfigurationModelSchema.ToJsonSchema( ConfigurationModelDescription.Get( typeof( PartyModel ) ) );
        TestHelper.Monitor.Info( schema.ToJsonString() );
        schema["x-ck-slots"]!.AsArray().Select( n => n!.GetValue<string>() ).ShouldBe( ["Party", "Local"] );
        schema["additionalProperties"]!["type"]!.AsArray().Select( n => n!.GetValue<string>() ).ShouldBe( ["boolean", "object"] );
        var props = schema["properties"]!.AsObject();
        props.ContainsKey( "Features" ).ShouldBeFalse();
        props["Defaults"]!["x-ck-defaults"]!.GetValue<bool>().ShouldBeTrue();
        props["PublicUrl"]!["x-ck-noDefaults"]!.GetValue<bool>().ShouldBeTrue();
        // A model without sections below it has no "Defaults".
        var passkey = ConfigurationModelSchema.ToJsonSchema( ConfigurationModelDescription.Get( typeof( PasskeyModel ) ) );
        passkey["properties"]!.AsObject().ContainsKey( "Defaults" ).ShouldBeFalse();
        passkey["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
    }
}
