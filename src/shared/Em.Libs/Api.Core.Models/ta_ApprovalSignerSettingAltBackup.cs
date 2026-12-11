using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Em.Api.Core.Models;

/// <summary>Ordered four-eyes backup of one alternate signer set step.</summary>
[Table("ta_ApprovalSignerSettingAltBackup")]
public class ta_ApprovalSignerSettingAltBackup
{
   /// <summary>Stored cApprovalSignerSettingAltBackupId value.</summary>
   [Key]
   [Column(TypeName = "char(26)")]
   public string cApprovalSignerSettingAltBackupId { get; set; } = string.Empty;
   /// <summary>The alternate step setting this backup belongs to.</summary>
   [Column(TypeName = "char(26)")]
   public string cApprovalSignerSettingAltId { get; set; } = string.Empty;
   /// <summary>Stored cUserId value.</summary>
   [Column(TypeName = "char(26)")]
   public string cUserId { get; set; } = string.Empty;
   /// <summary>Stored cApprovalSignerSettingAltBackupOrder value.</summary>
   [Column(TypeName = "int")]
   public int cApprovalSignerSettingAltBackupOrder { get; set; }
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
