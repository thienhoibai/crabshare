"""Prepare the WF05 shortage demo on the local development API (requires requests and Pillow).

Use the seeded accounts, sandbox payments and disabled email. The demo stops with
198 rejections, one ordinary decision and one unconfirmed second review.
"""
import getpass
import io
import os
from datetime import date, datetime, timedelta, timezone

import requests
from PIL import Image, ImageDraw


API = "http://localhost:5233/api"
TITLE = "DEMO WF05 · 200 con / 100 kg · xử lý thiếu hàng"
COUNT = 200


def call(client, method, path, **kwargs):
    response = client.request(method, API + path, timeout=60, allow_redirects=False, **kwargs)
    if not response.ok:
        raise RuntimeError(f"{method} {path}: {response.status_code} {response.text[:800]}")
    return response.json() if response.content else None


def login(name, password):
    client = requests.Session()
    auth = call(client, "POST", "/auth/login", json={"email": name + "@crabshare.local", "password": password})
    client.headers["Authorization"] = "Bearer " + auth["accessToken"]
    return client, auth["user"]


def prepare_batch(admin, farmer):
    batches = call(farmer, "GET", "/operators/me/batches?pageSize=100")["items"]
    batch = next((b for b in batches if b["title"] == TITLE), None)
    template = call(farmer, "GET", "/operators/me/batches/CS-2611-T1")
    if batch is None:
        terms = {"title": TITLE, "crabType": "FatteningMudCrab", "plannedQuantity": COUNT,
                 "hasHolding": False, "expectedAvgWeightG": 500, "expectedGrade": "Cấp 1",
                 "saleDays": 14, "deliveryRadiusKm": 200, "dispatchSiteId": template["dispatchSite"]["siteId"],
                 "expectedReceiptDate": str(date.today() + timedelta(days=10)), "floorPricePerKg": 300000,
                 "offtakeBuyerPartyId": template["offtakeBuyer"]["partyId"], "settlementBasis": "StandardCost",
                 "offers": [{"specCode": "FAT-XL-G1", "pricePerKg": 420000, "conversionWeightG": 500,
                             "offeredQuantity": COUNT}]}
        batch = call(admin, "POST", "/admin/batches", json={"batchMode": "T", "operatorId": template["operatorId"], "terms": terms})
    code = batch["batchCode"]
    path = "/batches/" + code
    if batch["status"] == "Draft":
        items = [{"category": "Seed", "description": "Cua đầu vào demo", "quantity": COUNT, "unit": "con", "unitPrice": 250000},
                 {"category": "Labour", "description": "Kiểm phẩm demo", "quantity": 1, "unit": "đợt", "unitPrice": 5000000},
                 {"category": "MortalityReserve", "description": "Dự phòng hao hụt demo", "quantity": 1, "unit": "đợt", "unitPrice": 2500000}]
        call(admin, "PUT", path + "/cost-plan", json={"items": items})
        call(admin, "POST", path + "/submit")
        batch["status"] = "PendingApproval"
    if batch["status"] == "PendingApproval":
        deadline = (datetime.now(timezone.utc) + timedelta(days=7)).isoformat()
        call(admin, "POST", "/admin" + path + "/approve", json={"preorderDeadline": deadline})
    return code


def prepare_order(farmer, customer, code):
    orders = call(farmer, "GET", "/operators/me/preorders", params={"batchCode": code})["items"]
    if orders:
        order = orders[0]
    else:
        sites = call(customer, "GET", "/me/sites?siteType=DeliveryAddress")
        site = next(s for s in sites if s["siteCode"] == "GIAO-KH-01")
        order = call(customer, "POST", "/preorders", json={"batchCode": code, "deliverySiteId": site["siteId"],
                     "lines": [{"specCode": "FAT-XL-G1", "mode": "ByCount", "qtyCrabs": 10}]})
    if order["status"] == "PendingDeposit":
        call(customer, "POST", "/dev/payments/simulate", json={"referenceCode": order["deposit"]["referenceCode"]})
    return order["orderNo"]


def receive(farmer, inspectors, path):
    purchase_orders = call(farmer, "GET", path + "/procurement-orders")
    if not purchase_orders:
        sample = call(farmer, "GET", "/batches/CS-2611-P1/procurement-orders")[0]
        purchase_orders = [call(farmer, "POST", path + "/procurement-orders", json={
            "supplierPartyId": sample["supplierPartyId"], "orderedOn": str(date.today()),
            "agreedSpec": "DEMO cua thịt 500 g/con", "quantity": COUNT, "unitPrice": 250000})]
    receipts = call(farmer, "GET", path + "/goods-receipts")
    receipt = receipts[0] if receipts else call(farmer, "POST", "/procurement-orders/" + purchase_orders[0]["poNo"] + "/receipts",
                   json={"originRegion": "Năm Căn (demo)", "harvestedOn": str(date.today()),
                         "declaredSpecies": "Scylla paramamosain", "declaredCount": COUNT, "declaredWeightKg": 100})
    if receipt["status"] == "Inspecting":
        qc = inspectors[receipt["qcUserId"]]
        route = "/goods-receipts/" + receipt["receiptNo"]
        for _ in range(receipt["acceptedCount"], COUNT):
            call(qc, "POST", route + "/inspections", json={"sex": "Male", "maturity": "Mature",
                 "speciesOk": True, "alive": True, "healthy": True, "twoClaws": True, "foodSafe": True, "weightG": 500})
        call(qc, "POST", route + "/complete")
    crabs = sorted(c["crabCode"] for c in call(farmer, "GET", path + "/crab-units"))
    if len(crabs) != COUNT:
        raise ValueError(f"Expected {COUNT} crabs, received {len(crabs)}")
    return crabs


def reject_demo(qc, decision, code):
    photo = Image.new("RGB", (640, 360), "white")
    ImageDraw.Draw(photo).text((32, 140), "DEMO LOCAL - WF05 - " + code, fill="black")
    stream = io.BytesIO()
    photo.save(stream, format="JPEG")
    call(qc, "POST", "/grade-decisions/" + decision + "/reject",
         data={"LiveStatus": "Weak", "FoodSafety": "Fail", "Reason": "Dữ liệu demo: cua yếu nặng sau khi nhận."},
         files={"Photo": ("demo.jpg", stream.getvalue(), "image/jpeg")})


def main():
    password = os.environ.get("CRABSHARE_DEMO_PASSWORD") or getpass.getpass("Local demo password: ")
    admin, _ = login("admin", password)
    farmer, _ = login("operator", password)
    customer, _ = login("customer", password)
    inspectors = {}
    for name in ("qc1", "qc2"):
        client, user = login(name, password)
        inspectors[user["userId"]] = client
    code = prepare_batch(admin, farmer)
    path = "/batches/" + code
    summary = call(admin, "GET", path + "/grading")
    print(f"{code}: {TITLE}", flush=True)
    if summary["received"] == COUNT and summary["approved"] + summary["rejected"] + summary["hold"] >= COUNT - 1:
        print("Demo already prepared. Existing decisions preserved.")
        return
    order_no = prepare_order(farmer, customer, code)
    crabs = receive(farmer, inspectors, path)
    decisions = {d["crabCode"]: d for d in call(farmer, "GET", path + "/grade-decisions")}
    sessions = call(farmer, "GET", path + "/measurement-sessions?status=Open&pageSize=100")["items"]
    open_sessions = {s["crabCode"]: s["sessionNo"] for s in sessions}
    # Only the inspector assigned when the receipt was finalized may weigh, after checking in at the farm.
    qc = inspectors[call(admin, "GET", path + "/grading")["assignedQcUserId"]]
    call(qc, "POST", "/qc" + path + "/grading/check-in")
    for index, crab in enumerate(crabs, 1):
        d = decisions.get(crab)
        if not d:
            session = open_sessions.get(crab)
            if not session:
                session = call(qc, "POST", "/measurement-sessions", json={"crabCode": crab, "procedure": "Manual"})["sessionNo"]
            d = call(qc, "POST", "/measurement-sessions/" + session + "/values",
                     json={"weightG": 500, "carapaceLengthCm": 9})["decision"]
        if d["status"] == "Draft" and index <= COUNT - 2:
            reject_demo(qc, d["decisionNo"], crab)
        elif d["status"] == "Draft" and index == COUNT:
            call(qc, "POST", "/grade-decisions/" + d["decisionNo"] + "/hold", json={"reason": "DEMO: cần QC thứ hai kiểm lại."})
        if index % 50 == 0:
            print(f"{index}/{COUNT}", flush=True)
    print(f"Demo order {order_no}. Summary:", call(admin, "GET", path + "/grading"))


if __name__ == "__main__":
    main()
