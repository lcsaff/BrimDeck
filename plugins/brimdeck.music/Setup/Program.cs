using BrimDeck.Core;
using BrimDeck.Native;

if (args is not [var player, var action, var library]) return 2;
var profile = player switch
{
    "--netease-patch" => NeteasePatch.Profile,
    "--kugou-patch" => KugouPatch.Profile,
    _ => null
};
return profile is null ? 2 : LibcefFile.RunElevated(profile, action, library);
