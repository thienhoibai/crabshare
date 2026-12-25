using CrabShare.Api.Common.Paging;

namespace CrabShare.Api.Tests;

/// <summary>Ô tìm nhận mã rút gọn đúng như màn hình hiện (#7K2M, #004).</summary>
public sealed class SearchWordsTests
{
    [Theory(DisplayName = "Từ có dấu # là mã: bỏ dấu # rồi so với cột mã, kể cả số ngắn gõ kèm tên")]
    [InlineData("#7K2M", "7K2M")]
    [InlineData("#004", "004")]
    [InlineData("Cua gạch #004", "004")]
    public void A_hash_marks_a_code(string typed, string code) => Assert.Equal((code, code), PagingExtensions.Words(typed)[^1]);

    [Fact(DisplayName = "Số ngắn gõ kèm tên vẫn là số trong tên, dấu # đứng một mình thì bỏ qua")]
    public void A_short_number_next_to_a_name_is_not_a_code()
    {
        var words = PagingExtensions.Words("tháng 12 #");
        Assert.Equal(["tháng", "12"], words.Select(w => w.Word));
        Assert.NotEqual("12", words[1].Code);
    }
}
