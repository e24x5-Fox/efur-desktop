using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Efur.Desktop;

internal enum PostKind { Images,Story,Video,Poll }
internal sealed class PostAttachment
{
    public string Path { get; set; }="";
    public double[]? Crop { get; set; }
    public int? TargetImageKiB { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] internal JsonObject? Uploaded;
    [System.Text.Json.Serialization.JsonIgnore] internal string Stamp="";
    internal string Signature()=>new FileInfo(Path) is var f?$"{f.Length}:{f.LastWriteTimeUtc.Ticks}:{string.Join(',',Crop??[])}:{TargetImageKiB}":"";
    internal BitmapSource Preview(int width=1200)
    {
        var f=new FileInfo(Path);if(f.Length>100_000_000)throw new IOException("Изображение больше 100 МБ.");
        BitmapSource image=RasterMedia.FirstFrame(File.ReadAllBytes(Path),0);
        if((long)image.PixelWidth*image.PixelHeight>80_000_000)throw new IOException("Изображение больше 80 мегапикселей.");
        if(Crop is { Length:4 })
        {
            int x=Math.Clamp((int)(Crop[0]*image.PixelWidth),0,image.PixelWidth-1),y=Math.Clamp((int)(Crop[1]*image.PixelHeight),0,image.PixelHeight-1);
            int w=Math.Clamp((int)(Crop[2]*image.PixelWidth),1,image.PixelWidth-x),h=Math.Clamp((int)(Crop[3]*image.PixelHeight),1,image.PixelHeight-y);image=new CroppedBitmap(image,new Int32Rect(x,y,w,h));
        }
        if(width>0&&image.PixelWidth>width)image=new TransformedBitmap(image,new System.Windows.Media.ScaleTransform((double)width/image.PixelWidth,(double)width/image.PixelWidth));
        image.Freeze();return image;
    }
    internal bool CanEncodeJpeg => System.IO.Path.GetExtension(Path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp";

    internal byte[] CompressImage(int targetKiB, CancellationToken cancellationToken = default)
    {
        if (!CanEncodeJpeg || targetKiB is < 16 or > 16384)
            throw new ArgumentException("Choose a static image and a target between 16 and 16384 KiB.");

        var source = Preview(4096);
        int limit = targetKiB * 1024;
        double scale = 1;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BitmapSource current = scale == 1 ? source : new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(scale, scale));
            byte[]? best = null;
            int low = 20, high = 95;
            while (low <= high)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int quality = (low + high) / 2;
                var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(current, null, null, null));
                using var output = new MemoryStream();
                encoder.Save(output);
                if (output.Length <= limit)
                {
                    best = output.ToArray();
                    low = quality + 1;
                }
                else high = quality - 1;
            }
            if (best is not null) return best;
            if (Math.Max(current.PixelWidth, current.PixelHeight) <= 32)
                throw new IOException("The image does not fit the selected size.");
            scale *= 0.75;
        }
    }

    internal byte[] CroppedPng()
    {var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(Preview(0),null,null,null));using var output=new MemoryStream();png.Save(output);return output.ToArray();}
}
internal sealed class PostDraft
{
    public string Owner { get; set; }="";
    public Guid Id { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public PostKind Kind { get; set; }
    public string Title { get; set; }="";
    public string Description { get; set; }="";
    public string Story { get; set; }="";
    public string Artist { get; set; }="";
    public string Source { get; set; }="";
    public int Rating { get; set; }
    public List<long> Categories { get; set; }=[];
    public List<long> Content { get; set; }=[];
    public List<long> Warnings { get; set; }=[];
    public List<string> Tags { get; set; }=[];
    public List<PostAttachment> Attachments { get; set; }=[];
    public string VideoCover { get; set; }="";
    public int? VideoCoverTargetKiB { get; set; }
    public string Question { get; set; }="";
    public List<string> Options { get; set; }=[];
    public bool MultipleVotes { get; set; }
    public bool HideFromNew { get; set; }
    public bool DisableComments { get; set; }
    public bool PreventDownloads { get; set; }
    public bool Comic { get; set; }
    public string ComicId { get; set; }="";
    public string ComicTitle { get; set; }="";
    public bool MayHavePublished { get; set; }
    public bool ConfirmedPublished { get; set; }
    internal static string Tag(string value)=>value.Trim().TrimStart('#').Replace(' ','_');
    internal void Validate(string owner)
    {
        if(owner.Length==0||Owner!=owner)throw new ArgumentException("Черновик принадлежит другому аккаунту.");
        if(!Enum.IsDefined(Kind))throw new ArgumentException("Неизвестный тип публикации.");
        if(MayHavePublished||ConfirmedPublished)throw new ArgumentException("Этот пост уже отправлялся. Сначала проверьте свой профиль, чтобы не создать дубликат.");
        if(Title.Length>240||Description.Length>50000||Story.Length>50000)throw new ArgumentException("Слишком длинный заголовок или текст.");
        if(Rating is <0 or >2||Categories.Count>3||Categories.Concat(Content).Concat(Warnings).Any(i=>i<0))throw new ArgumentException("Проверьте рейтинг и категории (не больше трёх).");
        if(Tags.Count>100||Tags.Any(t=>Tag(t).Length is <1 or >50))throw new ArgumentException("Допустимо до 100 тегов, каждый от 1 до 50 символов.");
        if(Source.Length>0&&(!Uri.TryCreate(Source,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")))throw new ArgumentException("Укажите ссылку на источник с http:// или https://.");
        if(Comic&&string.IsNullOrWhiteSpace(ComicId))throw new ArgumentException("Выберите комикс для этой страницы.");
        if(Kind==PostKind.Story&&Title.Trim().Length<4&&Story.Trim().Length<4)throw new ArgumentException("Для истории нужно хотя бы 4 символа в заголовке или тексте.");
        if(Kind is PostKind.Story or PostKind.Poll&&Attachments.Count>0)throw new ArgumentException("У истории или опроса не должно быть файлов.");
        if(Kind==PostKind.Poll&&(string.IsNullOrWhiteSpace(Question)||Question.Length>1000||Options.Count is <2 or >10||Options.Any(o=>string.IsNullOrWhiteSpace(o)||o.Length>240)||Options.Select(o=>o.Trim()).Distinct().Count()!=Options.Count))throw new ArgumentException("Для опроса нужны вопрос и 2–10 разных непустых вариантов ответа.");
        if(Kind is PostKind.Images or PostKind.Video)
        {
            if(Attachments.Count is <1 or >10||Kind==PostKind.Video&&Attachments.Count!=1)throw new ArgumentException("Выберите 1–10 изображений или одно видео.");
            foreach(var item in Attachments)
            {
                if(!File.Exists(item.Path))throw new FileNotFoundException("Файл черновика перемещён или удалён: "+System.IO.Path.GetFileName(item.Path));
                var file=new FileInfo(item.Path);if(file.Length is <=0 or >100_000_000)throw new ArgumentException("Каждый файл должен быть не больше 100 МБ.");
                string ext=System.IO.Path.GetExtension(item.Path).ToLowerInvariant();
                if(Kind==PostKind.Video?ext!=".mp4":ext is not (".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp"))throw new ArgumentException("Изображения: JPG, PNG, GIF, BMP, WebP. Видео: MP4.");
            }
        }
    }
    internal JsonObject Payload(IReadOnlyList<JsonObject> files,JsonObject? cover=null)
    {
        int type=Kind switch {PostKind.Story=>1,PostKind.Poll=>3,PostKind.Video=>4,_=>Attachments.Count>1?6:System.IO.Path.GetExtension(Attachments[0].Path).Equals(".gif",StringComparison.OrdinalIgnoreCase)?2:0};
        JsonArray Numbers(IEnumerable<long> values)=>new(values.Distinct().Order().Select(v=>JsonValue.Create(v)).ToArray());
        var result=new JsonObject { ["u"]=type,["r"]=Rating,["c"]=Numbers(Categories),["cf"]=Numbers(Content),["cw"]=Numbers(Warnings),["t"]=new JsonArray(Tags.Select(Tag).Distinct().Select(t=>JsonValue.Create(t)).ToArray()) };
        if(Kind==PostKind.Images)result["m"]=new JsonArray(files.Select(f=>(JsonNode)f.DeepClone()).ToArray());
        if(Kind==PostKind.Video){result["v"]=files[0].DeepClone();if(cover is not null)result["j"]=cover.DeepClone();}
        if(Kind!=PostKind.Poll&&!string.IsNullOrWhiteSpace(Title))result["f"]=Title.Trim();
        if(!string.IsNullOrWhiteSpace(Description))result["i"]=Description;
        if(!string.IsNullOrWhiteSpace(Artist))result["e"]=Artist.Trim();
        if(!string.IsNullOrWhiteSpace(Source))result["s"]=Source.Trim();
        if(Kind==PostKind.Story)result["g"]=Story;
        if(Kind==PostKind.Poll)result["p"]=new JsonObject { ["q"]=Question.Trim(),["o"]=new JsonArray(Options.Select(o=>JsonValue.Create(o.Trim())).ToArray()),["v"]=MultipleVotes };
        if(Comic){result["ic"]=true;result["ci"]=ComicId;}
        if(HideFromNew)result["x"]=true;if(DisableComments)result["dc"]=true;if(PreventDownloads)result["l"]=true;
        return result;
    }
}
internal sealed class PostPreset
{
    public string Name { get; set; } = "";
    public PostKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Story { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Source { get; set; } = "";
    public string Question { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public bool MultipleVotes { get; set; }
    public int Rating { get; set; }
    public List<long> Categories { get; set; } = [];
    public List<long> Content { get; set; } = [];
    public List<long> Warnings { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public bool HideFromNew { get; set; }
    public bool DisableComments { get; set; }
    public bool PreventDownloads { get; set; }
    public bool Comic { get; set; }
    public string ComicId { get; set; } = "";
    public string ComicTitle { get; set; } = "";

    internal static PostPreset Capture(string name, PostDraft draft) => new()
    {
        Name = name, Kind = draft.Kind, Title = draft.Title, Description = draft.Description, Story = draft.Story,
        Artist = draft.Artist, Source = draft.Source, Question = draft.Question, Options = [..draft.Options],
        MultipleVotes = draft.MultipleVotes, Rating = draft.Rating, Categories = [..draft.Categories],
        Content = [..draft.Content], Warnings = [..draft.Warnings], Tags = [..draft.Tags],
        HideFromNew = draft.HideFromNew, DisableComments = draft.DisableComments, PreventDownloads = draft.PreventDownloads,
        Comic = draft.Comic, ComicId = draft.ComicId, ComicTitle = draft.ComicTitle
    };

    internal void ApplyTo(PostDraft draft)
    {
        draft.Title = Title;
        draft.Description = Description;
        draft.Artist = Artist;
        draft.Source = Source;
        draft.Rating = Rating;
        draft.Categories = [..Categories];
        draft.Content = [..Content];
        draft.Warnings = [..Warnings];
        draft.Tags = [..Tags];
        draft.HideFromNew = HideFromNew;
        draft.DisableComments = DisableComments;
        draft.PreventDownloads = PreventDownloads;
        if (draft.Kind != Kind) return;
        draft.Story = Story;
        draft.Question = Question;
        draft.Options = [..Options];
        draft.MultipleVotes = MultipleVotes;
        draft.Comic = Comic;
        draft.ComicId = ComicId;
        draft.ComicTitle = ComicTitle;
    }
}

internal sealed class PostDraftStore(string directory)
{
    private string AccountKey(string owner) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner)))[..24];

    private string PathFor(string owner, Guid id) =>
        Path.Combine(directory, $"post-draft-{AccountKey(owner)}-{id:N}.bin");

    private string LegacyPath(string owner) => Path.Combine(directory, $"post-draft-{AccountKey(owner)}.bin");

    internal IReadOnlyList<PostDraft> LoadAll(string owner)
    {
        if (!Directory.Exists(directory)) return [];
        var drafts = new List<PostDraft>();
        string legacy = LegacyPath(owner);
        if (File.Exists(legacy))
        {
            var draft = Read<PostDraft>(legacy);
            CheckOwner(draft, owner);
            if (draft.Id == Guid.Empty)
                draft.Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("legacy-post-draft:" + owner)).AsSpan(0, 16));
            if (draft.UpdatedAt == default) draft.UpdatedAt = File.GetLastWriteTimeUtc(legacy);
            if (!File.Exists(PathFor(owner, draft.Id))) Write(PathFor(owner, draft.Id), draft);
            File.Delete(legacy);
        }

        foreach (string path in Directory.EnumerateFiles(directory, $"post-draft-{AccountKey(owner)}-*.bin"))
        {
            var draft = Read<PostDraft>(path);
            CheckOwner(draft, owner);
            if (draft.Id == Guid.Empty || !string.Equals(path, PathFor(owner, draft.Id), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Неверный идентификатор черновика.");
            if (!draft.ConfirmedPublished) drafts.Add(draft);
        }
        return drafts.OrderByDescending(draft => draft.UpdatedAt).ToList();
    }

    internal void Save(PostDraft draft)
    {
        if (draft.Owner.Length == 0 || draft.Id == Guid.Empty)
            throw new InvalidDataException("Не определён владелец или идентификатор черновика.");
        Write(PathFor(draft.Owner, draft.Id), draft);
    }

    internal void Delete(PostDraft draft) => File.Delete(PathFor(draft.Owner, draft.Id));

    private string PresetPath(string owner) => Path.Combine(directory, $"post-presets-{AccountKey(owner)}.bin");
    internal List<PostPreset> LoadPresets(string owner)
    {
        string path = PresetPath(owner);
        return File.Exists(path) ? Read<List<PostPreset>>(path) : [];
    }
    internal void SavePresets(string owner, List<PostPreset> presets) => Write(PresetPath(owner), presets);

    private static void CheckOwner(PostDraft draft, string owner)
    {
        if (draft.Owner != owner) throw new InvalidDataException("Аккаунт черновика не совпадает.");
    }

    private static T Read<T>(string path)
    {
        byte[] clear = SessionStore.Protect(File.ReadAllBytes(path), false);
        try { return JsonSerializer.Deserialize<T>(clear) ?? throw new InvalidDataException("Не удалось прочитать данные постов."); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(directory);
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(value);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, SessionStore.Protect(clear, true));
            File.Move(temp, path, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
