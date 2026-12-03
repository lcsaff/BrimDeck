namespace BrimDeck.Native;

// Whether the devices' batteries are wanted. Watch: a panel shows the devices page or the collapsed battery reading, so every
// source reads, the ones without events as often as DevicePolling has it. None: every source is stopped and lets its devices
// go.
public enum DeviceDemand { None, Watch }
