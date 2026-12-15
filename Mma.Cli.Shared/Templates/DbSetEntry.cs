namespace Mma.Cli.Shared.Templates
{
    public static class DbSetEntry
    {
        public const string Template = "            public virtual DbSet<$EntityName> $EntitySetName { get; set; }";
    }
}
