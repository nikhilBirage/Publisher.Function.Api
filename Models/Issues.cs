using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Publisher.Function.Api.Models
{
    public class Issues
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("publicationDate")]
        public string? PublicationDate { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("fileName")]
        public string? FileName { get; set; }

        [JsonPropertyName("fileLocation")]
        public string? FileLocation { get; set; }

        [JsonPropertyName("downloads")]
        public int Downloads { get; set; }
    }

    public class IssuesCollection
    {
        [JsonPropertyName("issues")]
        public List<Issues> Issues { get; set; } = new List<Issues>();
    }
}
