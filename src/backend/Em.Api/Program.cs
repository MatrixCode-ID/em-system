using Em.Api.Core;
using Em.Test.Api;

/*
   Configuration: copy emapi-config.example.json to ..\.artefacts\em-system\config\emapi-config.json next to the
   repo, then fill in the database and the initial admin password. The build copies that file to the output; it is not
   part of publish. EM_* environment variables override the file's content (see Helper.cs).
 */

var app = EmApp.BuildApp(args, builder => {
   var config = Em.Api.Helper.ApplyConfig(builder);
   builder.AddManagedStorageSettings();
   builder.AddNuPak();
   builder.AddSmtp();
   // Needs tables/060-objectstore.sql; turn off with "modules": { "objectStorage": false } or EM_MODULE_OBJECTSTORAGE=false.
   if (config.IsModuleEnabled("objectStorage", true)) {
      builder.AddObjectStorage();
   }

   // Image Storage (originals, variants, public links below /image-store); needs tables/130-image.sql, its views
   // and Object Storage. Turn off with "modules": { "imageStorage": false } or EM_MODULE_IMAGESTORAGE=false.
   if (config.IsModuleEnabled("imageStorage", true)) {
      builder.AddImageStorage();
   }

   // Push notifications (device registration, Firebase sender, Push Notification Manager); needs
   // tables/140-push.sql then views/vi_PushDevice.sql. Turn off with "modules": { "pushNotifications": false } or
   // EM_MODULE_PUSHNOTIFICATIONS=false.
   if (config.IsModuleEnabled("pushNotifications", true)) {
      builder.AddPushNotifications();
   }

   // Log engine (telemetry, audit, Log Manager); needs tables/070-log-audit.sql and 071-log-store.sql.
   // Turn off with "modules": { "logServer": false } or EM_MODULE_LOGSERVER=false.
   if (config.IsModuleEnabled("logServer", true)) {
      builder.AddLogServer();
   }

   // Business Module Manager (tenants); needs tables/080-tenant.sql and views/vi_Tenant.sql.
   // Turn off with "modules": { "business": false } or EM_MODULE_BUSINESS=false.
   if (config.IsModuleEnabled("business", true)) {
      builder.AddBusinessModuleManager();
   }

   builder.AddLocalBinaryStorage(config.Storage.BinaryPath);
   if (config.IsModuleEnabled("test")) {
      builder.AddTestModule();
   }
});

app.Run();
