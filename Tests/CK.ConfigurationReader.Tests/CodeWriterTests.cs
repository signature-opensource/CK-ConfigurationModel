using CK.CodeGen;
using CK.Core;
using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using static CK.Testing.MonitorTestHelper;

namespace CK.ConfigurationReader.Tests;

[TestFixture]
public class CodeWriterTests
{
    static UserMessageCollector Collector() => new UserMessageCollector( new CurrentCultureInfo( new TranslationService(), NormalizedCultureInfo.CodeDefault ) );

    static ImmutableConfigurationSection Section( string key, string json ) => ImmutableConfigurationSection.CreateFromJson( "Test", key, json );

    [Test]
    public void the_generated_description_creates_the_models_without_reflection()
    {
        var workspace = CodeWorkspace.Create();
        workspace.EnsureAssemblyReference( typeof( RootModel ) );
        workspace.EnsureAssemblyReference( typeof( ConfigurationModelDescription ) );
        workspace.EnsureAssemblyReference( typeof( System.Collections.Immutable.ImmutableArray ) );
        var host = workspace.Global.FindOrCreateNamespace( "CK._g" ).CreateType( "public static class Host" );
        var writer = new ConfigurationModelCodeWriter( host );
        writer.TryGetDescription( TestHelper.Monitor, typeof( RootModel ), out var root ).ShouldBeTrue();
        // Once per model: the nested PasskeyModel and SchemeModel are already generated.
        writer.TryGetDescription( TestHelper.Monitor, typeof( PasskeyModel ), out var passkey ).ShouldBeTrue();
        host.Append( "public static global::CK.Core.ConfigurationModelDescription Root => " ).Append( root! ).Append( ";" ).NewLine()
            .Append( "public static global::CK.Core.ConfigurationModelDescription Passkey => " ).Append( passkey! ).Append( ";" ).NewLine();
        writer.TryGetDescription( TestHelper.Monitor, typeof( UnsupportedModel ), out _ ).ShouldBeFalse();

        var path = Path.Combine( TestHelper.TestProjectFolder, "bin", "Generated", $"CodeWriter{Guid.NewGuid():N}.dll" );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        var r = new CK.CodeGen.CodeGenerator( CodeWorkspace.Factory ).Generate( workspace, path, skipCompilation: false, loader: Assembly.LoadFrom );
        r.LogResult( TestHelper.Monitor );
        r.Success.ShouldBeTrue();
        var hostType = r.Assembly!.GetType( "CK._g.Host" ).ShouldNotBeNull();
        var d = (ConfigurationModelDescription)hostType.GetProperty( "Root" )!.GetValue( null )!;
        var p = (ConfigurationModelDescription)hostType.GetProperty( "Passkey" )!.GetValue( null )!;
        // The same description as the reflection (but the default values that are for the schema).
        var reflected = ConfigurationModelDescription.Get( typeof( RootModel ) );
        d.Properties.Select( x => (x.Name, x.Kind, x.IsRequired, x.IsNullable, x.Level, x.IsSecret, x.IsPerDeployment, x.SchemaUri) )
         .ShouldBe( reflected.Properties.Select( x => (x.Name, x.Kind, x.IsRequired, x.IsNullable, x.Level, x.IsSecret, x.IsPerDeployment, x.SchemaUri) ) );
        d.Find( "Passkey" )!.Model.ShouldBeSameAs( p );

        // A model read with the generated description: only RpId is configured, the defaults are kept (the
        // required member is set by the reader, not by a constructor).
        var c = Collector();
        var m = (PasskeyModel?)ConfigurationModelReader.TryRead( p, [Section( "Passkey", """{ "RpId": "example.com" }""" )], "Test:Passkey", c );
        m.ShouldNotBeNull();
        m.RpId.ShouldBe( "example.com" );
        m.Timeout.ShouldBe( TimeSpan.FromMinutes( 5 ) );

        var root2 = (RootModel?)ConfigurationModelReader.TryRead( d,
                                                                  [Section( "Root", """{ "Count": "7", "Cultures": "fr, en", "Passkey": { "RpId": "x.org" }, "Schemes": { "A": { "Authority": "https://a", "ClientId": "a" } }, "Lifetimes": { "A": "00:00:30" } }""" )],
                                                                  "Test:Root",
                                                                  c );
        root2.ShouldNotBeNull();
        root2.Count.ShouldBe( 7 );
        root2.Cultures.ShouldBe( ["fr", "en"] );
        root2.Passkey!.RpId.ShouldBe( "x.org" );
        root2.Schemes["a"].ClientId.ShouldBe( "a" );
        root2.Lifetimes["a"].ShouldBe( TimeSpan.FromSeconds( 30 ) );

        var root3 = (RootModel?)ConfigurationModelReader.TryRead( d, [Section( "Root", """{ "ConnectionString": { "$SECRET": "Back:Db" }, "Databases": { "h": "x" } }""" )], "Test:Root", c );
        root3.ShouldNotBeNull();
        root3.ConnectionString!.Value.SecretName.ShouldBe( "Back:Db" );
        root3.Databases["h"].Value.ShouldBe( "x" );
    }

    [Test]
    public void the_generated_description_sets_the_inherited_properties()
    {
        var workspace = CodeWorkspace.Create();
        workspace.EnsureAssemblyReference( typeof( DerivedModel ) );
        workspace.EnsureAssemblyReference( typeof( ConfigurationModelDescription ) );
        workspace.EnsureAssemblyReference( typeof( System.Collections.Immutable.ImmutableArray ) );
        var host = workspace.Global.FindOrCreateNamespace( "CK._g" ).CreateType( "public static class Host" );
        var writer = new ConfigurationModelCodeWriter( host );
        writer.TryGetDescription( TestHelper.Monitor, typeof( DerivedModel ), out var derived ).ShouldBeTrue();
        host.Append( "public static global::CK.Core.ConfigurationModelDescription Derived => " ).Append( derived! ).Append( ";" ).NewLine();

        var path = Path.Combine( TestHelper.TestProjectFolder, "bin", "Generated", $"CodeWriter{Guid.NewGuid():N}.dll" );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        var r = new CK.CodeGen.CodeGenerator( CodeWorkspace.Factory ).Generate( workspace, path, skipCompilation: false, loader: Assembly.LoadFrom );
        r.LogResult( TestHelper.Monitor );
        r.Success.ShouldBeTrue();
        var d = (ConfigurationModelDescription)r.Assembly!.GetType( "CK._g.Host" ).ShouldNotBeNull().GetProperty( "Derived" )!.GetValue( null )!;
        d.Properties.Select( x => x.Name ).ShouldBe( ConfigurationModelDescription.Get( typeof( DerivedModel ) ).Properties.Select( x => x.Name ) );

        // The setters of the base class are called on the derived model.
        var c = Collector();
        var m = (DerivedModel?)ConfigurationModelReader.TryRead( d, [Section( "D", """{ "Name": "n", "Level": 3, "Extra": 4 }""" )], "Test:D", c );
        m.ShouldNotBeNull();
        m.Name.ShouldBe( "n" );
        m.Level.ShouldBe( 3 );
        m.Extra.ShouldBe( 4 );
    }

    [Test]
    public void the_generated_description_has_the_slots()
    {
        var workspace = CodeWorkspace.Create();
        workspace.EnsureAssemblyReference( typeof( PartyModel ) );
        workspace.EnsureAssemblyReference( typeof( ConfigurationModelDescription ) );
        workspace.EnsureAssemblyReference( typeof( ImmutableConfigurationSection ) );
        workspace.EnsureAssemblyReference( typeof( Microsoft.Extensions.Configuration.IConfigurationSection ) );
        workspace.EnsureAssemblyReference( typeof( System.Collections.Immutable.ImmutableArray ) );
        var host = workspace.Global.FindOrCreateNamespace( "CK._g" ).CreateType( "public static class Host" );
        var writer = new ConfigurationModelCodeWriter( host );
        writer.TryGetDescription( TestHelper.Monitor, typeof( PartyModel ), out var party ).ShouldBeTrue();
        host.Append( "public static global::CK.Core.ConfigurationModelDescription Party => " ).Append( party! ).Append( ";" ).NewLine();

        var path = Path.Combine( TestHelper.TestProjectFolder, "bin", "Generated", $"CodeWriter{Guid.NewGuid():N}.dll" );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        var r = new CK.CodeGen.CodeGenerator( CodeWorkspace.Factory ).Generate( workspace, path, skipCompilation: false, loader: Assembly.LoadFrom );
        r.LogResult( TestHelper.Monitor );
        r.Success.ShouldBeTrue();
        var d = (ConfigurationModelDescription)r.Assembly!.GetType( "CK._g.Host" ).ShouldNotBeNull().GetProperty( "Party" )!.GetValue( null )!;
        d.Slots.ShouldNotBeNull().SectionKinds.ShouldBe( ["Party", "Local"] );

        var c = Collector();
        var m = (PartyModel?)ConfigurationModelReader.TryRead( d, [Section( "Local", """{ "DefaultAssembly": "A", "HttpEndpoint": true }""" )], "Test:Local", c );
        m.ShouldNotBeNull().DefaultAssembly.ShouldBe( "A" );
        m.Features.Keys.ShouldBe( ["HttpEndpoint"] );
    }

    [Test]
    public void the_generated_description_has_the_entries()
    {
        var workspace = CodeWorkspace.Create();
        workspace.EnsureAssemblyReference( typeof( ClientsModel ) );
        workspace.EnsureAssemblyReference( typeof( ConfigurationModelDescription ) );
        workspace.EnsureAssemblyReference( typeof( ImmutableConfigurationSection ) );
        workspace.EnsureAssemblyReference( typeof( Microsoft.Extensions.Configuration.IConfigurationSection ) );
        workspace.EnsureAssemblyReference( typeof( System.Collections.Immutable.ImmutableArray ) );
        var host = workspace.Global.FindOrCreateNamespace( "CK._g" ).CreateType( "public static class Host" );
        var writer = new ConfigurationModelCodeWriter( host );
        writer.TryGetDescription( TestHelper.Monitor, typeof( ClientsModel ), out var clients ).ShouldBeTrue();
        host.Append( "public static global::CK.Core.ConfigurationModelDescription Clients => " ).Append( clients! ).Append( ";" ).NewLine();

        var path = Path.Combine( TestHelper.TestProjectFolder, "bin", "Generated", $"CodeWriter{Guid.NewGuid():N}.dll" );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        var r = new CK.CodeGen.CodeGenerator( CodeWorkspace.Factory ).Generate( workspace, path, skipCompilation: false, loader: Assembly.LoadFrom );
        r.LogResult( TestHelper.Monitor );
        r.Success.ShouldBeTrue();
        var d = (ConfigurationModelDescription)r.Assembly!.GetType( "CK._g.Host" ).ShouldNotBeNull().GetProperty( "Clients" )!.GetValue( null )!;
        var entries = d.Entries.ShouldNotBeNull();
        entries.IsNoDefaults.ShouldBeTrue();
        entries.Model.ShouldNotBeNull().Slots.ShouldNotBeNull().SectionKinds.ShouldBe( ["Client"] );

        var c = Collector();
        var m = (ClientsModel?)ConfigurationModelReader.TryRead( d, [Section( "PartyClient", """{ "App": { "Types": [ "A" ], "NgApp": true } }""" )], "Test:PartyClient", c );
        var app = m.ShouldNotBeNull().Clients["App"];
        app.Types.ShouldBe( ["A"] );
        app.Features.Keys.ShouldBe( ["NgApp"] );
    }

    public sealed class Holder
    {
        public static DerivedModel Instance { get; } = new DerivedModel { Name = "initial", Level = 1 };
    }

    [Test]
    public void the_generated_description_For_sets_the_values_on_an_existing_instance()
    {
        var workspace = CodeWorkspace.Create();
        workspace.EnsureAssemblyReference( typeof( DerivedModel ) );
        workspace.EnsureAssemblyReference( typeof( ConfigurationModelDescription ) );
        workspace.EnsureAssemblyReference( typeof( System.Collections.Immutable.ImmutableArray ) );
        var host = workspace.Global.FindOrCreateNamespace( "CK._g" ).CreateType( "public static class Host" );
        var writer = new ConfigurationModelCodeWriter( host );
        writer.TryGetDescriptionFor( TestHelper.Monitor, typeof( DerivedModel ), "global::CK.ConfigurationReader.Tests.CodeWriterTests.Holder.Instance", out var forInstance ).ShouldBeTrue();
        host.Append( "public static global::CK.Core.ConfigurationModelDescription ForInstance => " ).Append( forInstance! ).Append( ";" ).NewLine();

        var path = Path.Combine( TestHelper.TestProjectFolder, "bin", "Generated", $"CodeWriter{Guid.NewGuid():N}.dll" );
        Directory.CreateDirectory( Path.GetDirectoryName( path )! );
        var r = new CK.CodeGen.CodeGenerator( CodeWorkspace.Factory ).Generate( workspace, path, skipCompilation: false, loader: Assembly.LoadFrom );
        r.LogResult( TestHelper.Monitor );
        r.Success.ShouldBeTrue();
        var d = (ConfigurationModelDescription)r.Assembly!.GetType( "CK._g.Host" ).ShouldNotBeNull().GetProperty( "ForInstance" )!.GetValue( null )!;

        // The read values are set on the instance, the others keep their value.
        var c = Collector();
        var m = ConfigurationModelReader.TryRead( d, [Section( "D", """{ "Level": 3 }""" )], "Test:D", c );
        m.ShouldBeSameAs( Holder.Instance );
        Holder.Instance.Level.ShouldBe( 3 );
        Holder.Instance.Name.ShouldBe( "initial" );
    }
}
