/* /qc/grading — Buổi đo được phân cho tôi (mỗi Lô một việc GradingSession) và các con bị giữ lại chờ tôi
   xác nhận lần hai (việc SecondReview, mỗi con một việc, gom theo Lô). Việc của một Lô tự đóng khi mọi con đã có
   quyết định, nên có thêm ô chọn Lô (gấp lại) để xem lại hoặc đổi hạng con đã duyệt (BR-157). */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { OpBtn, OpMore, Select } from '../../shared/ui/console'
import { useLotNames } from '../../shared/lots/lots'
import { KindListPage } from './TaskRows'

function OpenOtherLot() {
  const lots = useLotNames()
  const navigate = useNavigate()
  const [code, setCode] = useState('')
  return (
    <OpMore label="Mở Lô khác">
      <form
        className="op-toolbar"
        onSubmit={(e) => {
          e.preventDefault()
          if (code) navigate(`/qc/grading/${encodeURIComponent(code)}`)
        }}
      >
        <Select className="op-toolbar__grow" value={code} onChange={(e) => setCode(e.target.value)} aria-label="Chọn Lô">
          <option value="">Chọn Lô</option>
          {lots.list.map((l) => <option key={l.code} value={l.code}>{l.title}</option>)}
        </Select>
        <OpBtn type="submit" variant="ghost" disabled={!code}>Mở</OpBtn>
      </form>
    </OpMore>
  )
}

export default function GradingListPage() {
  return (
    <KindListPage kinds={['GradingSession', 'SecondReview']} title="Cân và phân hạng" empty="Chưa có buổi đo nào được phân cho bạn">
      <OpenOtherLot />
    </KindListPage>
  )
}
