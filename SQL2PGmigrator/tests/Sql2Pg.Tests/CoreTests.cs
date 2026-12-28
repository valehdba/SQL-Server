using System.Text;
using Sql2Pg.Core;
using Xunit;

namespace Sql2Pg.Tests;

public class CoreTests
{
    private static SourceColumn Column(string type, short length = 0, byte precision = 0, byte scale = 0,
        IdentitySpec? identity = null, string? collation = null, string name = "c", bool nullable = true) =>
        new(name, type, length, precision, scale, nullable, identity, null, null, collation);

    [Theory]
    [InlineData("bit", 1, 0, 0, "boolean")]
    [InlineData("tinyint", 1, 3, 0, "smallint")]
    [InlineData("nvarchar", 100, 0, 0, "varchar(50)")]
    [InlineData("nvarchar", -1, 0, 0, "text")]
    [InlineData("varchar", 20, 0, 0, "varchar(20)")]
    [InlineData("decimal", 17, 38, 10, "numeric(38,10)")]
    [InlineData("money", 8, 19, 4, "numeric(19,4)")]
    [InlineData("float", 8, 53, 0, "double precision")]
    [InlineData("datetime2", 8, 27, 7, "timestamp(6)")]
    [InlineData("datetimeoffset", 10, 34, 3, "timestamptz(3)")]
    [InlineData("uniqueidentifier", 16, 0, 0, "uuid")]
    [InlineData("varbinary", -1, 0, 0, "bytea")]
    public void MapsTypes(string type, short length, byte precision, byte scale, string expected) =>
        Assert.Equal(expected, TypeMapper.Map(Column(type, length, precision, scale)).PgType);

    [Theory]
    [InlineData("((0))", "((0))")]
    [InlineData("(N'it''s')", "('it''s')")]
    [InlineData("(getdate())", "(LOCALTIMESTAMP)")]
    [InlineData("(newid())", "(gen_random_uuid())")]
    [InlineData("([Qty]>(0) AND [Qty]<=(10))", "(\"qty\">(0) AND \"qty\"<=(10))")]
    [InlineData("([Qty] IS NOT NULL)", "(\"qty\" IS  NOT  NULL )")]
    public void TranslatesPortableExpressions(string source, string expected) =>
        Assert.Equal(expected, ExpressionTranslator.Translate(source, new Dictionary<string, string> { ["Qty"] = "qty" }));

    [Theory]
    [InlineData("(dateadd(day,(1),getdate()))")]
    [InlineData("('a'+'b')")]
    [InlineData("([Unknown]>(0))")]
    [InlineData("([Qty] like '[0-9]%')")]
    [InlineData("(0); DROP TABLE x")]
    public void RejectsNonPortableExpressions(string source) =>
        Assert.Null(ExpressionTranslator.Translate(source, new Dictionary<string, string> { ["Qty"] = "qty" }));

    [Theory]
    [InlineData("db.example.com", null, "db.example.com")]
    [InlineData("db.example.com", 14330, "db.example.com,14330")]
    public void SourcePortIsAppendedToTheServer(string server, int? port, string expected) =>
        Assert.Equal(expected, new SourceSettings { Server = server, Port = port }.DataSource);

    [Fact]
    public void PortCannotBeGivenTwice() =>
        Assert.Throws<ArgumentException>(() => new SourceSettings { Server = "host,1433", Port = 1433 }.DataSource);

    [Fact]
    public void BooleanDefaultsBecomeLiterals()
    {
        var none = new Dictionary<string, string>();
        Assert.Equal("TRUE", ExpressionTranslator.TranslateDefault("((1))", "boolean", none));
        Assert.Equal("FALSE", ExpressionTranslator.TranslateDefault("((0))", "boolean", none));
    }

    [Fact]
    public void LongNamesAreShortenedWithoutCollision()
    {
        var a = Naming.Normalize(new string('ə', 60) + "a", true);
        var b = Naming.Normalize(new string('ə', 60) + "b", true);
        Assert.NotEqual(a, b);
        Assert.True(Encoding.UTF8.GetByteCount(a) <= Naming.MaxBytes);
    }

    [Fact]
    public void CopyTextIsEscaped()
    {
        var sb = new StringBuilder();
        CopyRowWriter.Escape(sb, "a\tb\nc\\N", false, "c", false);
        Assert.Equal("a\\tb\\nc\\\\N", sb.ToString());
    }

    [Fact]
    public void NulAndBrokenSurrogatesAreNotSilentlyLost()
    {
        Assert.Throws<InvalidDataException>(() => CopyRowWriter.Escape(new StringBuilder(), "a\0", false, "c", false));
        Assert.Throws<InvalidDataException>(() => CopyRowWriter.Escape(new StringBuilder(), "\uD800x", false, "c", false));
        var sb = new StringBuilder();
        CopyRowWriter.Escape(sb, "a\0b", false, "c", true);
        Assert.Equal("ab", sb.ToString());
    }

    [Fact]
    public void MaximumDatesStayInRange() =>
        Assert.Equal("9999-12-31 23:59:59.999999", CopyRowWriter.FormatTimestamp(DateTime.MaxValue));

    [Fact]
    public void ForeignKeysToUnselectedTablesAreReported()
    {
        var table = new SourceTable(new TableRef("dbo", "Child"), [Column("int", name: "ParentId")], [],
            [new SourceForeignKey("FK_x", new TableRef("dbo", "Parent"), ["ParentId"], ["Id"], "CASCADE", "NO_ACTION", false, false)], [], 0);
        var plan = PlanBuilder.Build([table], new MigrationOptions(), 17);
        Assert.Empty(plan.Tables[0].ForeignKeys);
        Assert.Contains(plan.Warnings, w => w.Contains("not selected"));
        Assert.Equal("\"public\".\"child\"", plan.Tables[0].Target);
    }
}
