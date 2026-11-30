namespace BakAgain.Tests.PlayMode.UI {
    using BakAgain.UI;
    using NUnit.Framework;
    using SimpleFileBrowser;

    /// <summary>
    /// The mods folder on Linux is under ~/.config, a hidden folder. The picker's own "show hidden" toggle is
    /// left out on a narrow window, so a player could not browse there (forum p131, TASK-1163).
    /// </summary>
    public class FilePickerHiddenFoldersTests {
        [TearDown]
        public void TearDown() {
            if (FileBrowser.IsOpen) FileBrowser.HideDialog(invokeCancelCallback: true);
        }

        [Test]
        public void TheModZipPickerShowsHiddenFolders() {
            FileBrowser.ShowHiddenFiles = false;

            MetaMenu.PickZip("pick", _ => { });

            Assert.That(FileBrowser.IsOpen, Is.True, "the picker opened");
            Assert.That(FileBrowser.ShowHiddenFiles, Is.True, "hidden folders shown");
        }
    }
}
