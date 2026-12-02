using System;
using System.IO;
using System.Linq;
using Fmpostor.Server.WebAdmin;
using Xunit;

namespace Fmpostor.Tests
{
    public class UpdateServiceTests
    {
        [Fact]
        public void UpdatePackageNeverCarriesLocalConfiguration()
        {
            var staging = Path.Combine(Path.GetTempPath(), "fmp_update_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(staging, "sub"));
            try
            {
                foreach (var name in new[]
                         {
                             "Fmpostor.Server", "config.json", "Config.Development.json", "config.example.json",
                             "webadmin_auth.json", "Fmpostor.Server.staticwebassets.endpoints.json", "sub/config.json",
                         })
                {
                    File.WriteAllText(Path.Combine(staging, name), "{}");
                }

                var removed = UpdateService.RemoveLocalStateFiles(staging).Select(p => p.Replace('\\', '/')).OrderBy(p => p).ToList();

                Assert.Equal(new[] { "Config.Development.json", "config.json", "sub/config.json", "webadmin_auth.json" }, removed);
                Assert.True(File.Exists(Path.Combine(staging, "Fmpostor.Server")));
                Assert.True(File.Exists(Path.Combine(staging, "config.example.json")));
                Assert.True(File.Exists(Path.Combine(staging, "Fmpostor.Server.staticwebassets.endpoints.json")));
            }
            finally
            {
                Directory.Delete(staging, true);
            }
        }
    }
}
