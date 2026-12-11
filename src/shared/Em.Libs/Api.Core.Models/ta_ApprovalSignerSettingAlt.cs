using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Em.Api.Core.Models;

/// <summary>Signer of one main-set step in one alternate signer set; a missing row means the step is not set.</summary>
[Table("ta_ApprovalSignerSettingAlt")]
public class ta_ApprovalSignerSettingAlt
{
   /// <summary>Stored cApprovalSignerSettingAltId value.</summary>
   [Key]
   [Column(TypeName = "char(26)")]
   public string cApprovalSignerSettingAltId { get; set; } = string.Empty;
   /// <summary>The main-set step setting this row belongs to.</summary>
   [Column(TypeName = "char(26)")]
   public string cApprovalSignerSettingId { get; set; } = string.Empty;
   /// <summary>Declared name of the alternate set.</summary>
   [Column(TypeName = "varchar(50)")]
   public string cApprovalSignerSettingAltSet { get; set; } = string.Empty;
   /// <summary>Whether the module supplies the primary signer when requested.</summary>
   [Column(TypeName = "bit")]
   public bool cApprovalSignerSettingAltDynamic { get; set; }
   /// <summary>Whether the set passes over the step.</summary>
   [Column(TypeName = "bit")]
   public bool cApprovalSignerSettingAltSkip { get; set; }
   /// <summary>Configured primary user; null for Dynamic Signer and Skip.</summary>
   [Column(TypeName = "char(26)")]
   public string? cUserId { get; set; }
   /// <summary>Stored ustamp value.</summary>
   [Column(TypeName = "datetime2")]
   public DateTime ustamp { get; set; }
   /// <summary>Stored datestamp value.</summary>
   [Column(TypeName = "datetime2")]
   public DateTime datestamp { get; set; }
   /// <summary>Stored json_object value.</summary>
   [Column(TypeName = "nvarchar(max)")]
   public string? json_object { get; set; }
}
