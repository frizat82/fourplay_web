namespace FourPlayWebApp.Shared.Models.Data.Dtos;

// How many of the caller's devices get this sport's push alerts. The app compares it with whether
// the device in hand is subscribed: some elsewhere but none here (e.g. a new phone) shows a
// "notifications aren't on for this phone" prompt.
public class PushDeviceCountDto
{
    public int Count { get; set; }
}
