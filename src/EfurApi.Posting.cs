using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Efur.Desktop;

internal sealed class PostResultUncertainException(Exception? inner=null):Exception("Ответ о публикации не получен. Пост мог появиться. Проверьте свой профиль перед созданием нового поста; повторная отправка этого черновика заблокирована.",inner);
internal sealed partial class EfurApi
{
    public IReadOnlyList<(long Id,string Name)> UploadCategories=>categoryNames.Select(p=>(p.Key,Locale.Get("post_category_"+p.Key,p.Value))).ToList();
    public Task<JsonNode?> PostQuota(CancellationToken cancel=default){RequireLogin();return Cloud("getQuota2",new(){["v"]="a"},cancel);}
    private async Task<JsonObject> UploadPostContent(HttpContent content,string extension,string mime,CancellationToken cancel,Action<long,long>? report)
    {
        RequireLogin();string filename=Guid.NewGuid().ToString("N")+extension;
        using var request=new HttpRequestMessage(HttpMethod.Post,BaseUrl+"files/"+filename);request.Headers.Add("X-Parse-Session-Token",Token);request.Content=report is null ? content : new PostUploadContent(content, report);request.Content.Headers.ContentType=new MediaTypeHeaderValue(mime);
        CheckCooldown();CountNetworkRequest();using var response=await uploadClient.SendAsync(request,cancel);ObserveResponse(response);string body=await response.Content.ReadAsStringAsync(cancel);
        JsonNode? file;
        try { file=JsonNode.Parse(body); }
        catch (System.Text.Json.JsonException) { throw new ApiException($"Не удалось загрузить файл. Ответ сервера: HTTP {(int)response.StatusCode}.",(int)response.StatusCode); }
        if(!response.IsSuccessStatusCode||string.IsNullOrWhiteSpace(file.S("name")))throw new ApiException(file.S("error","Не удалось загрузить файл."),(int)response.StatusCode);
        return new(){["__type"]="File",["name"]=file.S("name"),["url"]=file.S("url")};
    }
    internal async Task<JsonObject> UploadPostAttachment(PostAttachment file,bool video,CancellationToken cancel,CompressedPostMedia? compressed=null,Action<long,long>? report=null)
    {
        string signature=file.Signature();if(file.Uploaded is not null&&file.Stamp==signature)return file.Uploaded;
        JsonObject uploaded;
        if(compressed is not null)uploaded=await UploadPostContent(new ByteArrayContent(compressed.Bytes),compressed.Extension,compressed.Mime,cancel,report);
        else if(file.Crop is not null){byte[] bytes=await Task.Run(file.CroppedPng,cancel);if(bytes.Length>100_000_000)throw new IOException("Обрезанное изображение больше 100 МБ.");uploaded=await UploadPostContent(new ByteArrayContent(bytes),".png","image/png",cancel,report);}
        else {string ext=Path.GetExtension(file.Path).ToLowerInvariant();if(!video&&ext!=".gif")await Task.Run(()=>file.Preview(100),cancel);string mime=video?"video/mp4":ext switch {".gif"=>"image/gif",".png"=>"image/png",".webp"=>"image/webp",".bmp"=>"image/bmp",_=>"image/jpeg"};using var stream=File.OpenRead(file.Path);uploaded=await UploadPostContent(new StreamContent(stream),ext,mime,cancel,report);}
        if(file.Signature()!=signature)throw new IOException("Файл изменился во время загрузки. Выберите его повторно.");file.Uploaded=uploaded;file.Stamp=signature;return uploaded;
    }
    internal async Task<JsonNode?> PublishPost(PostDraft draft,Action<PostDraft> save,Action<string> progress,CancellationToken cancel,Action<string,long,long>? uploadProgress=null)
    {
        RequireLogin();draft.Validate(User.S("objectId"));cancel.ThrowIfCancellationRequested();var quota=await PostQuota(cancel);
        if(quota.L("q")<=0)throw new ApiException("Квота публикаций исчерпана. Дождитесь её обновления.",0);
        bool video = draft.Kind == PostKind.Video;
        PostAttachment? coverAttachment = video && draft.VideoCover.Length > 0
            ? new() { Path = draft.VideoCover, TargetImageKiB = draft.VideoCoverTargetKiB }
            : null;
        var prepared = new Dictionary<PostAttachment, (string Signature, CompressedPostMedia? Content, long Size)>();
        foreach (var attachment in draft.Attachments.Concat(coverAttachment is null ? [] : new[] { coverAttachment }))
        {
            cancel.ThrowIfCancellationRequested();
            string signature = attachment.Signature();
            CompressedPostMedia? content = null;
            if (attachment.TargetImageKiB is int target)
            {
                progress("Сжатие: " + Path.GetFileName(attachment.Path));
                content = await PostMediaCompression.Prepare(attachment, target, cancel);
            }
            else if (attachment.Crop is not null)
            {
                byte[] bytes = await Task.Run(attachment.CroppedPng, cancel);
                if (bytes.Length > 100_000_000) throw new IOException("Обрезанное изображение больше 100 МБ.");
                content = new(bytes, ".png", "image/png");
            }
            if (attachment.Signature() != signature) throw new IOException("Файл изменился во время подготовки.");
            prepared.Add(attachment, (signature, content, content?.Bytes.LongLength ?? new FileInfo(attachment.Path).Length));
        }

        if (quota?["m"] is not null && prepared.Values.Sum(item => item.Size) / 1_000_000d > quota.L("m"))
            throw new ApiException("Файлы превышают доступную квоту размера.", 0);

        Task<JsonObject> UploadPrepared(PostAttachment attachment, bool isVideo, string label)
        {
            var item = prepared[attachment];
            if (attachment.Signature() != item.Signature) throw new IOException("Файл изменился после подготовки.");
            return UploadPostAttachment(attachment, isVideo, cancel, item.Content,
                uploadProgress is null ? null : (sent, total) => uploadProgress(label, sent, total));
        }

        var files = new List<JsonObject>();
        for (int i = 0; i < draft.Attachments.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            string label = $"Файл {i + 1} из {draft.Attachments.Count}";
            progress($"Загрузка: {label}…");
            files.Add(await UploadPrepared(draft.Attachments[i], video, label));
        }
        JsonObject? cover = null;
        if (coverAttachment is not null)
        {
            progress("Загрузка обложки видео…");
            cover = await UploadPrepared(coverAttachment, false, "Обложка видео");
        }
        cancel.ThrowIfCancellationRequested();var payload=draft.Payload(files,cover);payload["z"]=204;
        CheckCooldown();bool requestStarted=false;draft.MayHavePublished=true;save(draft);progress("Публикация…");
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,BaseUrl+"functions/createPost3");request.Headers.Add("X-Parse-Session-Token",Token);request.Content=new StringContent(payload.ToJsonString(),Encoding.UTF8,"application/json");
            InvalidateReadCache();CheckCooldown();requestStarted=true;CountNetworkRequest();using var response=await client.SendAsync(request,cancel);ObserveResponse(response);string text=await response.Content.ReadAsStringAsync(cancel);JsonNode? body;
            try{body=JsonNode.Parse(text);}catch{throw new PostResultUncertainException();}
            if(body?["error"] is not null){draft.MayHavePublished=false;save(draft);throw new ApiException(body.S("error"),(int)body.L("code"));}
            if(!response.IsSuccessStatusCode||body is not JsonObject||!((JsonObject)body).ContainsKey("result"))throw new PostResultUncertainException();
            draft.ConfirmedPublished=true;draft.MayHavePublished=false;save(draft);return body["result"]?.DeepClone();
        }
        catch(ApiException){if(!requestStarted){draft.MayHavePublished=false;save(draft);}throw;}
        catch(PostResultUncertainException){throw;}
        catch(Exception ex){throw new PostResultUncertainException(ex);}
        finally{InvalidateReadCache();}
    }
}
