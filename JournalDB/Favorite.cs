using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JournalDB
{
    public class Favorite
    {
        [Key]
        public int FavoriteID { get; set; }
        public int UserID { get; set; }
        public int MessageID { get; set; }
        public bool IsFavorite { get; set; }
        public string Note { get; set; }
    }
}
