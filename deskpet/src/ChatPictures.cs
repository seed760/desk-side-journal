using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        // Media lives beside the chat store. State files contain only opaque identifiers.
        private IEnumerable<string> PictureFolders()
        {
            yield return Path.Combine(ChatDataDirectory, "chat-pictures");
            if (!String.Equals(ChatDataDirectory, DataDirectory, StringComparison.OrdinalIgnoreCase))
                yield return Path.Combine(DataDirectory, "chat-pictures");
        }

        private static bool IsPictureId(string value)
        {
            Guid parsed;
            return Guid.TryParseExact(value, "N", out parsed);
        }

        private string StoreChatPicture(ChatImageAttachment picture)
        {
            string id = Guid.NewGuid().ToString("N");
            string folder = PictureFolders().First();
            try { Persist(Path.Combine(folder, id + ".pic"), picture.Bytes); }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException) ||
                    recoveryPath == null || UsingRecoveryDirectory) throw;
                folder = Path.Combine(Path.GetDirectoryName(recoveryPath), "chat-pictures");
                Persist(Path.Combine(folder, id + ".pic"), picture.Bytes);
            }
            return id;
        }

        private IEnumerable<string> AllPictureFolders()
        {
            var folders = PictureFolders();
            if (recoveryPath != null)
                folders = folders.Concat(new[] { Path.Combine(Path.GetDirectoryName(recoveryPath), "chat-pictures") });
            return folders.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        internal string ChatPicturePath(string id)
        {
            if (!IsPictureId(id)) return null;
            return AllPictureFolders().Select(f => Path.Combine(f, id + ".pic")).FirstOrDefault(File.Exists);
        }

        internal static bool CanRelinkPicture(ChatEntry turn)
        {
            return turn.Role == "user" && turn.LearningReviewed && turn.SentAtUtc.HasValue &&
                (turn.Content == "［图片］" || turn.Content.StartsWith("［图片］ ", StringComparison.Ordinal));
        }

        internal void RelinkChatPicture(string persona, ChatEntry original, ChatImageAttachment picture)
        {
            if (picture == null) throw new ArgumentNullException("picture");
            Access(state => {
                if (state.PersonaId != persona || !CanRelinkPicture(original))
                    throw new InvalidOperationException("请回到原来的对话重新选图。");
                var candidates = state.Character(persona).Turns.Where(t => CanRelinkPicture(t) &&
                    t.SentAtUtc == original.SentAtUtc && t.Content == original.Content && t.PictureId == original.PictureId).Take(2).ToList();
                if (candidates.Count != 1 || ChatPicturePath(candidates[0].PictureId) != null)
                    throw new InvalidOperationException("这条消息已更改，请重新打开聊天记录。");
                return candidates[0];
            }, true, cleanPictures: true, newPicture: picture);
        }

        private void RemoveChatPicture(string id)
        {
            if (!IsPictureId(id)) return;
            foreach (var folder in AllPictureFolders()) TryDeletePicture(Path.Combine(folder, id + ".pic"));
        }

        private static void TryDeletePicture(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Called while holding the same mutex as companion.json, after its atomic replacement.
        // Restart also clears an orphan left by interruption between the two file writes.
        private void SweepChatPictures(CompanionState state)
        {
            var retained = new HashSet<string>(state.Characters.SelectMany(p => p.Turns)
                .Select(t => t.PictureId).Concat(state.Characters.SelectMany(p=>p.Letters??new List<ChatLetter>()).Select(l=>l.PictureId))
                .Where(IsPictureId), StringComparer.OrdinalIgnoreCase);
            foreach (string folder in AllPictureFolders())
            {
                try
                {
                    if (!Directory.Exists(folder)) continue;
                    foreach (string path in Directory.GetFiles(folder, "*.pic"))
                    {
                        string id = Path.GetFileNameWithoutExtension(path);
                        if (IsPictureId(id) && !retained.Contains(id)) TryDeletePicture(path);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
