using System.Text.RegularExpressions;

namespace PropFlow.Modules.AiClassification.Application.ResidentDraftReview;

public static class ResidentDraftFallback
{
    private const string VehicleType = @"(?:xe may|xe tay ga|xe so|o to|xe hoi|xe dap|xe dien|xe ban tai|xe tai|xe mo to)";
    private const string Color = @"(?:trang|den|do|xanh(?: duong| la(?: cay)?| dam| nhat| reu| navy)?|vang|bac|xam|ghi|cam|tim|hong|nau|kem|be)";
    private const string Location = @"\b(?:phong (?:tam|ngu|khach|bep|giat|ve sinh)|nha (?:tam|ve sinh)|bep|wc|toilet|ban cong|hanh lang|san thuong|cau thang|san choi|tang (?:ham|tret|\d+)|ham (?:xe|b\d+)|trong can ho|ngoai can ho|sanh)\b";
    private const string RepairObject = @"(?:voi(?: nuoc)?|ong (?:nuoc|thoat nuoc)|bon (?:cau|nuoc|rua)|chau rua|may (?:lanh|dieu hoa|giat|bom)|dieu hoa|o cam|cong tac|bong den|quat|cua(?: so)?|khoa cua|tran nha|tuong|san nha|thang may|thiet bi)";
    private const string Fault = @"(?:ro ri|(?:ro|ri) nuoc|chay (?:nuoc|yeu)|thieu nuoc|mat (?:dien|nuoc)|khong (?:lanh|chay|hoat dong|bat duoc|mo duoc|tat duoc|khoa duoc|thoat nuoc)|bi (?:ro|ri|hong|vo|be|tac|nghet|ket|chap|tham|nut|hu|gay)|ngap nuoc|tham nuoc|nuoc (?:tran|yeu|duc)|chay no)";

    public static IReadOnlyList<string> Check(string description)
    {
        var text = MovingDraftEvidence.Plain(description);
        text = Regex.Replace(text, @"[^\S\r\n]+", " ");
        var missing = new List<string>();

        if (Has(text, @"\b(?:hoa hoan|chay no|chay (?:lon|nha|toa nha)|dien giat|mui gas|ro ri (?:khi|gas)|(?:co nguoi|nguoi) (?:bi )?ket (?:trong )?thang may|mac ket trong thang may)\b"))
        {
            Require(missing, "location", Has(text, Location) || Has(text, @"\btrong thang may\b"));
        }
        else if (Has(text, @"\b(?:luu tru|qua dem|khach o lai|khach (?:den )?(?:tham|choi)|(?:nguoi )?vieng tham|(?:dang ky|bao) khach|(?:dang ky|co) (?:nguoi|ban|nguoi than) (?:den )?(?:tham|choi|o lai))\b"))
        {
            Require(missing, "visitor_name", HasVisitorName(text));
            if (Has(text, @"\b(?:luu tru|qua dem|o lai)\b"))
                Require(missing, "visit_duration", Has(text, @"\b(?:(?:\d+|mot|hai|ba|bon|nam|sau|bay|tam|chin|muoi)\s+(?:ngay|dem|tuan|thang)|qua dem (?:nay|hom nay)|(?:den|toi|ket thuc(?: vao)?)\s+(?:ngay\s+)?(?:\d{1,2}[/.-]\d{1,2}(?:[/.-]\d{2,4})?|mai|ngay mai|chu nhat|thu\s+(?:hai|ba|tu|nam|sau|bay|[2-7])))\b"));
        }
        else if (Has(text, @"\b(?:dang ky (?:them |moi |gui )?(?:the xe|bien so|xe)|the (?:giu|gui) xe)\b") ||
                 Has(text, $@"\b(?:dang ky|cap the(?: cho)?)\s+{VehicleType}\b"))
        {
            Require(missing, "vehicle_type", Has(text, $@"\b{VehicleType}\b"));
            Require(missing, "vehicle_plate", Has(text, @"\b\d{2}\s*[a-z]{1,2}\d?\s*[-.]?\s*\d{3,5}(?:[.-]\d{2,3})?\b"));
            Require(missing, "vehicle_color", Has(text, $@"\b(?:mau\s*[:=]?\s*|bo sung:\s*){Color}\b"));
        }
        else if (MovingDraftEvidence.IsMoving(description) || Has(text, @"\b(?:giao noi that|giao do noi that|chuyen (?:quat|pc|sofa|giuong|may giat))\b"))
        {
            Require(missing, "moving_items", MovingDraftEvidence.HasItems(description));
            Require(missing, "moving_direction", MovingDraftEvidence.HasDirection(description) ||
                Has(text, @"\b(?:bo sung:\s*(?:vao|ra)\b|giao (?:do )?noi that vao)"));
        }
        else
        {
            var hasLocation = Has(text, Location);
            var hasFault = Has(text, $@"\b{Fault}\b");
            var hasRepairObject = Has(text, $@"\b{RepairObject}\b");
            var knownService = Has(text, @"\b(?:sua|(?<!phong )(?<!nha )ve sinh|don dep|thi cong|bao tri|lap dat|thay the|thong tac|tac nghen|(?:bao|xu ly) su co)\b");

            if (knownService || hasFault && (hasRepairObject || hasLocation))
            {
                var describedWork = Has(text, $@"\b(?:sua|thay|kiem tra|ve sinh|lap(?: dat)?|bao tri|thong tac)\s+(?:lai\s+)?{RepairObject}\b") ||
                    Has(text, @"\b(?:lau (?:san|nha|kinh)|don rac|son (?:tuong|tran)|lap dat (?:noi that|tu|ke)|thi cong (?:son|lat|tran|san))\b") ||
                    hasLocation && Has(text, @"\b(?:don dep|ve sinh)\s+(?:(?:o|tai|trong)\s+)?(?:phong|nha|bep|ban cong|hanh lang|sanh|tang)\b");
                Require(missing, "request_details", hasFault || describedWork);
                Require(missing, "location", hasLocation);
            }
            else if (Has(text, @"\b(?:dang ky|dat lich|su dung|muon|can) dich vu\b"))
            {
                missing.Add("service_type");
            }
            else
            {
                Require(missing, "request_details", Has(text, @"\b(?:(?:kiem tra|tra cuu|xem|cap lai|nhan lai|giai thich) (?:hoa don|cong no|bien lai)|(?:hoa don|cong no) (?:bi )?(?:sai|thieu|tinh trung)|(?:phan anh|bao cao)\s+(?:tieng on|rac thai|mui hoi|vi pham)|tieng on (?:o|tu|trong))\b"));
            }
        }

        return missing;
    }

    private static bool HasVisitorName(string text) =>
        Has(text, @"\b(?:ho(?: va)? ten|ten (?:khach|nguoi tham)|(?:khach|nguoi tham|nguoi vieng tham)(?:\s+den\s+tham)?\s+(?:ten|la)|(?:ban|nguoi than)\s+ten)\s*[:=]?\s*(?!(?:chua|khong|ban|anh ay|chi ay|nguoi|cua|toi|minh|gi)\b)[a-z]+[ \t]+(?!(?:o|den|tham|se|vao|ngay|chua|khong|tu|luc|qua|cua)\b)[a-z]+\b") ||
        Has(text, @"\b(?:dang ky (?:khach|luu tru)(?: cho)?|bo sung:)\s+(?:anh |chi |em |ong |ba )?(?:nguyen|tran|le|pham|hoang|huynh|phan|vu|vo|dang|bui|do|ngo|duong|ly|truong|mai|ho)\s+(?!chua\b|khong\b|den\b|tham\b|se\b)[a-z]+\b") ||
        // A direct answer containing only a name must not depend on a surname/nationality list.
        Has(text, @"(?:^|\r?\n)\s*bo sung:\s*(?:anh |chi |em |ong |ba )?(?!(?:chua|khong|ngay|hom|mai|toi|minh|khach|nguoi|luc|sang|chieu|thu|den|tham|o|se|co|ban|hen|mau|bien|loai)\b)(?!(?:mot|hai|ba|bon|nam|sau|bay|tam|chin|muoi)\s+(?:ngay|dem|tuan|thang)\b)[a-z]+(?:[ \t]+(?!(?:chua|khong|biet|ten|ngay|hom|mai|luc|o|den|tham|se|vao|qua|cua)\b)[a-z]+){1,5}[.!]?\s*(?:$|\r?\n)");

    private static bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant);

    private static void Require(List<string> missing, string field, bool provided)
    {
        if (!provided) missing.Add(field);
    }
}
