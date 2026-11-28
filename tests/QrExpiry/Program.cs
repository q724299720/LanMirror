using System.Reflection;
using LanMirror;

using var receiver = new ReceiverEngine();
void Set(string name, object value) => typeof(ReceiverEngine).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(receiver, value);
void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); }
// Move only the expiry deadline; the production polling entry point and ticket generation remain real.
Set("token", "expired-test-ticket"); Set("expires", DateTimeOffset.UtcNow.AddSeconds(-1));
var oldQr = receiver.PairUri;
var player = receiver.PlayerUri;
await receiver.PollAsync();
Check(receiver.PairUri != oldQr, "poll automatically replaces an expired unpaired QR");
Check(receiver.PlayerUri == player, "QR renewal preserves the media path");
var fresh = receiver.PairUri;
await receiver.PollAsync();
Check(receiver.PairUri == fresh, "a current QR is not refreshed on every tick");
Set("claimed", true); Set("expires", DateTimeOffset.UtcNow.AddMinutes(-10));
await receiver.PollAsync();
Check(receiver.PairUri == fresh, "an accepted session is not reset by QR expiry");
