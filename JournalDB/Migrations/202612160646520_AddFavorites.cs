namespace JournalDB.Migrations
{
    using System;
    using System.Data.Entity.Migrations;
    
    public partial class AddFavorites : DbMigration
    {
        public override void Up()
        {
            CreateTable(
                "dbo.Favorites",
                c => new
                    {
                        FavoriteID = c.Int(nullable: false, identity: true),
                        UserID = c.Int(nullable: false),
                        MessageID = c.Int(nullable: false),
                        IsFavorite = c.Boolean(nullable: false),
                        Note = c.String(),
                    })
                .PrimaryKey(t => t.FavoriteID);
            
        }
        
        public override void Down()
        {
            DropTable("dbo.Favorites");
        }
    }
}
