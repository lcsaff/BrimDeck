using BrimDeck.Native;

if (args is not [var dataFolder] || !Path.IsPathFullyQualified(dataFolder)) return 2;
try { return NoticeBannerRegistry.RestoreAll(dataFolder) ? 0 : 1; }
catch (Exception ex) when (ex is not OutOfMemoryException) { return 1; }
