using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private static IEnumerable<MemoryNode> NotebookNotes(StoredPersona owner)
        { return owner.NotebookArchive==null ? owner.Memories : owner.Memories.Concat(owner.NotebookArchive); }

        private static bool NotebookAccessAllowed(MemoryNode n,string scope,ZhihuAccountService account)
        {
            return !n.DiarySuperseded && (String.IsNullOrEmpty(n.Binding) || n.Binding==scope) &&
                ReadingAccess.Allowed(n.ReadAccess,account,n.Binding!=null && IsPostMemory(n.Kind) && n.LearningKind!="discussion");
        }

        // The library projects original notebook records into the sky. It is separate from the
        // writer's and chat model's view: old fixed notes do not become freshly written diaries.
        internal DiaryWorldSnapshot GetDiaryLibrary(string personaId)
        {
            return Access(s=>{
                if (s.PersonaId!=personaId) return new DiaryWorldSnapshot();
                var owner=s.Character(personaId);
                var world=BuildDiaryWorld(owner);
                var scope=Zhihu.ReadingScope;
                var now=DateTime.UtcNow;
                foreach (var note in NotebookNotes(owner).Where(n=>NotebookAccessAllowed(n,scope,Zhihu))) {
                    string category=IsInteractionPreference(note) ? "相处偏好" : note.LearningKind=="focus" ? "近期关注" :
                        note.Kind==MemoryKind.Interest ? "兴趣" : note.Kind==MemoryKind.Letter ? "知乎娘来信" :
                        note.Kind==MemoryKind.Reading ? "阅读手记" : "相处回忆";
                    string title=note.NotebookTitle ?? note.Topic;
                    if (String.IsNullOrWhiteSpace(title)) title=Clip(String.Join(" ",note.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries)),32);
                    var aliases=new List<string>{category,note.Source,note.LearnedWith};
                    if (note.Evidence!=null) aliases.AddRange(note.Evidence);
                    world.Pages.Add(new DiaryPage { Id="note:"+note.Id,NotebookSource=note,Title=title,Text=note.Text,
                        Kind="notebook",State=category+(note.Pinned ? " · 已固定" : ""),Reason=note.Source,
                        Strength=(int)Math.Round(MemoryStrength(note,now)*100),UpdatedAtUtc=DiaryTime(note.UpdatedUtc),
                        Aliases=aliases.Where(a=>!String.IsNullOrWhiteSpace(a)).ToList() });
                }
                return world;
            });
        }

        internal string NotebookPostUrl(string personaId,DiaryPage page)
        {
            if (page==null || page.NotebookSource==null) return null;
            return Access(s=>{
                if (s.PersonaId!=personaId) return null;
                var note=MutableNode(s.Character(personaId),page.NotebookSource.Id,page.NotebookSource);
                return note!=null && ZhihuOfficialClient.IsPostUrl(note.Url) ? note.Url : null;
            });
        }

        internal bool ChangeNotebookNote(string personaId,DiaryPage page,string title,string text)
        {
            if (page==null || page.NotebookSource==null) return false;
            var expected=page.NotebookSource;
            if (title==null && text==null) return DeleteMemory(personaId,expected.Id,expected);
            if (String.IsNullOrWhiteSpace(title) || title.Length>120 || String.IsNullOrWhiteSpace(text) || text.Length>MaxMemoryText) return false;
            return EditMemory(personaId,expected.Id,text,expected,title.Trim());
        }

        internal bool SetNotebookPinned(string personaId,DiaryPage page,bool pin)
        {
            return page!=null && page.NotebookSource!=null && SetMemoryPinned(personaId,page.NotebookSource.Id,pin,page.NotebookSource);
        }
    }
}
